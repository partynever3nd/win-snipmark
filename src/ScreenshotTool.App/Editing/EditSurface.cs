using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: InternalsVisibleTo("ScreenshotTool.Tests")]

namespace ScreenshotTool.App;

public sealed partial class EditSurface : Canvas
{
    private sealed record Scene(int Width, int Height, Matrix BasePose, Annotation[] Marks)
    {
        internal Scene Reframe(int w, int h, Matrix transform) =>
            new(w, h, BasePose * transform, Marks.Select(m => m.Transform(transform)).ToArray());
    }

    private readonly BitmapSource _original;
    private readonly Stack<Scene> _undo = new(), _redo = new();
    private DrawingGroup? _mosaic;
    private Scene _scene;
    private CropSelection? _crop;
    private int _selected = -1;
    private string _tool = "select";
    private MarkStyle _defaults = new(Colors.OrangeRed, 4, 1, 24, false);
    private MarkStyle _marker = new(Colors.Gold, 20, .38, 24, false);
    private string? _lastProperty;
    private bool _adjustingStyle;
    private double Unit => 1 / Math.Max(.01, ViewScale);

    public EditSurface(BitmapSource initial)
    {
        _original = initial;
        _scene = new(initial.PixelWidth, initial.PixelHeight, Matrix.Identity, Array.Empty<Annotation>());
        Width = initial.PixelWidth;
        Height = initial.PixelHeight;
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors.Arrow;
    }

    public event Action? Changed;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public bool HasSelection => _selected >= 0 && _selected < _scene.Marks.Length;
    public string? SelectedTool => HasSelection ? _scene.Marks[_selected].Kind : null;
    public bool IsTextEditing => _input != null;
    public Int32Rect CropRect => _crop?.Region ?? new Int32Rect(0, 0, _scene.Width, _scene.Height);
    private double _scale = 1;
    public double ViewScale
    {
        get => _scale;
        set
        {
            if (_scale == value) return;
            _scale = value;
            InvalidateVisual();
        }
    }

    public string Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            CommitText();
            if (value == "crop") { BeginCrop(); return; }
            _crop = null;
            _tool = value;
            Cursor = value switch { "text" => Cursors.IBeam, "select" => Cursors.Arrow, _ => Cursors.Cross };
            ClearSelection();
        }
    }

    private MarkStyle StyleForTool => _tool == "select" && HasSelection
        ? _scene.Marks[_selected].Style : _tool == "highlighter" ? _marker : _defaults;
    public Color Ink { get => StyleForTool.Ink; set => SetStyle(StyleForTool with { Ink = value }); }
    public double ThicknessValue { get => StyleForTool.Size; set => SetStyle(StyleForTool with { Size = Math.Clamp(value, .1, 512) }); }
    public double OpacityValue { get => StyleForTool.Alpha; set => SetStyle(StyleForTool with { Alpha = Math.Clamp(value, 0, 1) }); }
    public double FontSizeValue { get => StyleForTool.TextSize; set => SetStyle(StyleForTool with { TextSize = Math.Clamp(value, 1, 512) }); }
    public bool Filled { get => StyleForTool.Filled; set => SetStyle(StyleForTool with { Filled = value }); }

    internal void BeginStyleAdjustment()
    {
        _adjustingStyle = true;
        _lastProperty = null;
    }

    internal void EndStyleAdjustment()
    {
        _adjustingStyle = false;
        _lastProperty = null;
    }

    private void SetStyle(MarkStyle next, [CallerMemberName] string? property = null)
    {
        if (next == StyleForTool) return;
        if (_tool == "select" && HasSelection && SelectedTool != "mosaic")
        {
            var changed = _scene.Marks[_selected] with { Style = next };
            // Coalesce only values from the same drag, regardless of pauses.
            bool merge = _adjustingStyle && _lastProperty == property;
            _lastProperty = property;
            Push(Replace(_selected, changed), _selected, merge);
        }
        else if (_tool == "highlighter") _marker = next;
        else _defaults = next;
    }

    private void Notify()
    {
        InvalidateVisual();
        Changed?.Invoke();
    }

    public void ClearSelection()
    {
        StopGesture();
        _selected = -1;
        _lastProperty = null;
        Notify();
    }

    private Scene Replace(int index, Annotation mark)
    {
        var marks = (Annotation[])_scene.Marks.Clone();
        marks[index] = mark;
        return _scene with { Marks = marks };
    }

    private void Load(Scene scene, int selection = -1)
    {
        _scene = scene;
        _selected = selection;
        Width = scene.Width;
        Height = scene.Height;
        Notify();
    }

    private void Push(Scene scene, int selection = -1, bool merge = false)
    {
        if (!merge || !CanUndo) _undo.Push(_scene);
        _redo.Clear();
        Load(scene, selection);
    }

    public void Undo() => Restore(_undo, _redo);
    public void Redo() => Restore(_redo, _undo);
    private void Restore(Stack<Scene> source, Stack<Scene> target)
    {
        if (_crop != null || _drag != Drag.None) return;
        CommitText();
        _lastProperty = null;
        if (!source.TryPop(out var restored)) return;
        target.Push(_scene);
        Load(restored);
    }

    public void DeleteSelection()
    {
        if (!HasSelection || IsTextEditing || _drag != Drag.None) return;
        _lastProperty = null;
        Push(_scene with { Marks = _scene.Marks.Where((_, i) => i != _selected).ToArray() });
    }

    public void Rotate()
    {
        CommitText();
        if (_crop != null || _drag != Drag.None) return;
        _lastProperty = null;
        var clockwise = new Matrix(0, 1, -1, 0, _scene.Height, 0);
        Push(_scene.Reframe(_scene.Height, _scene.Width, clockwise));
    }

    public void BeginCrop()
    {
        CommitText();
        _crop = new CropSelection(_scene.Width, _scene.Height);
        _tool = "crop";
        Cursor = Cursors.Cross;
        ClearSelection();
    }

    public void SetCropRatio(double ratio)
    {
        _crop?.SetRatio(ratio);
        Notify();
    }

    public void CancelCrop() { if (_crop != null) Tool = "select"; }

    public void ApplyCrop()
    {
        if (_crop == null) return;
        var r = _crop.Region;
        StopGesture();
        _crop = null;
        _tool = "select";
        Cursor = Cursors.Arrow;
        if (r.Width == _scene.Width && r.Height == _scene.Height) { Notify(); return; }
        var shift = new Matrix(1, 0, 0, 1, -r.X, -r.Y);
        Push(_scene.Reframe(r.Width, r.Height, shift));
    }

    private void DrawMark(DrawingContext dc, Annotation mark)
    {
        if (mark.Kind != "mosaic") { mark.Draw(dc); return; }
        var r = mark.OnCanvas;
        if (r.Width < .1 || r.Height < .1) return;
        if (_mosaic is null)
        {
            var tiled = new DrawingGroup();
            RenderOptions.SetBitmapScalingMode(tiled, BitmapScalingMode.NearestNeighbor);
            using (var ctx = tiled.Open()) ctx.DrawImage(Mosaic.Pixelate(_original), OriginalBounds);
            tiled.Freeze();
            _mosaic = tiled;
        }
        var edges = new Rect(new Point(Math.Floor(r.Left), Math.Floor(r.Top)), new Point(Math.Ceiling(r.Right), Math.Ceiling(r.Bottom)));
        dc.PushClip(new RectangleGeometry(edges));
        dc.PushTransform(new MatrixTransform(_scene.BasePose));
        dc.DrawDrawing(_mosaic);
        dc.Pop();
        dc.Pop();
    }

    private Rect OriginalBounds => new(0, 0, _original.PixelWidth, _original.PixelHeight);

    private void Paint(DrawingContext dc, bool preview)
    {
        dc.PushTransform(new MatrixTransform(_scene.BasePose));
        dc.DrawImage(_original, OriginalBounds);
        dc.Pop();
        for (int i = 0; i < _scene.Marks.Length; i++)
        {
            if (preview && (_erased.Contains(i) || i == _editing)) continue;
            var mark = preview && _selected == i && _working != null ? _working : _scene.Marks[i];
            DrawMark(dc, mark);
        }
        if (!preview) return;
        if (_working != null && _drag == Drag.Draw) DrawMark(dc, _working);
        if (HasSelection && _input == null) DrawHandles(dc, _working ?? _scene.Marks[_selected]);
        _crop?.Draw(dc, Unit);
    }

    protected override void OnRender(DrawingContext dc) => Paint(dc, true);

    public BitmapSource Export()
    {
        CommitText();
        if (_drag != Drag.None)
        {
            EndGesture(_previous);
            if (IsMouseCaptured) ReleaseMouseCapture();
        }
        if (_scene.Marks.Length == 0 && _scene.BasePose.IsIdentity &&
            _scene.Width == _original.PixelWidth && _scene.Height == _original.PixelHeight)
            return _original;
        // Only draw document content. Rendering the live visual would leak selection
        // handles, IME controls and other decorations into the clipboard.
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen()) Paint(dc, false);
        var result = new RenderTargetBitmap(_scene.Width, _scene.Height, 96, 96, PixelFormats.Pbgra32);
        result.Render(drawing);
        result.Freeze();
        return result;
    }
}
