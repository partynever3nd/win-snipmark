using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ScreenshotTool.App;

public sealed partial class EditSurface
{
    private enum Drag { None, Draw, Erase, Move, Resize, Crop }
    private Drag _drag;
    private Point _down, _previous;
    private readonly List<Point> _trail = new();
    private readonly HashSet<int> _erased = new();
    private Annotation? _working;
    private int _handle;
    private TextBox? _input;
    private int _editing = -1;
    private Annotation? _typing;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.Handled || _drag != Drag.None) return;
        if (IsTextEditing)
        {
            // A click elsewhere ends the current text edit. Starting a second
            // empty editor here would keep Enter and Ctrl+C trapped in it.
            CommitText();
            Focus();
            e.Handled = true;
            return;
        }
        Focus();
        StartGesture(e.GetPosition(this), e.ClickCount);
        if (_drag != Drag.None && !CaptureMouse()) CancelGesture();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_drag != Drag.None) ContinueGesture(p);
        else if (_crop != null) Cursor = _crop.CursorAt(p, Unit);
        else if (_tool == "select") Cursor = HandleAt(p) >= 0 ? Cursors.Cross :
            HitMark(p) >= 0 ? Cursors.SizeAll : Cursors.Arrow;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_drag == Drag.None) return;
        EndGesture(e.GetPosition(this));
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (_drag != Drag.None) CancelGesture();
        base.OnLostMouseCapture(e);
    }

    private Point Within(Point p) => new(Math.Clamp(p.X, 0, Width), Math.Clamp(p.Y, 0, Height));

    // A high zoom level allows subpixel drags. Snap each mask to complete image
    // pixels before preview and history so rotations cannot move a 1px strip.
    private Annotation SnapMask(Annotation mask)
    {
        var r = mask.OnCanvas;
        double x = Math.Clamp(Math.Floor(r.Left), 0, Width - 1);
        double y = Math.Clamp(Math.Floor(r.Top), 0, Height - 1);
        return mask with
        {
            Pose = Matrix.Identity,
            A = new Point(x, y),
            B = new Point(Math.Clamp(Math.Ceiling(r.Right), x + 1, Width),
                Math.Clamp(Math.Ceiling(r.Bottom), y + 1, Height))
        };
    }

    private int HitMark(Point p)
    {
        for (int i = _scene.Marks.Length - 1; i >= 0; i--)
            if (!_erased.Contains(i) && _scene.Marks[i].Hit(p, 5 * Unit)) return i;
        return -1;
    }

    private static Point[] Grips(Annotation mark)
    {
        if (mark.HasEndpoints) return new[] { mark.Pose.Transform(mark.A), mark.Pose.Transform(mark.B) };
        if (!mark.HasArea) return Array.Empty<Point>();
        var box = mark.OnCanvas;
        return new[] { box.TopLeft, box.TopRight, box.BottomRight, box.BottomLeft };
    }

    private int HandleAt(Point p)
    {
        if (!HasSelection) return -1;
        return Array.FindIndex(Grips(_scene.Marks[_selected]), h => (h - p).Length <= 9 * Unit);
    }

    private void DrawHandles(DrawingContext dc, Annotation mark)
    {
        var blue = new SolidColorBrush(Color.FromRgb(10, 132, 255));
        if (!mark.HasEndpoints)
        {
            var outline = mark.OnCanvas;
            var pad = mark.Kind is "mosaic" or "text" ? 2 * Unit : mark.Style.Size / 2 + 3 * Unit;
            outline.Inflate(pad, pad);
            dc.DrawRectangle(null, new Pen(Brushes.White, 2 * Unit), outline);
            dc.DrawRectangle(null, new Pen(blue, Unit) { DashStyle = DashStyles.Dash }, outline);
        }
        foreach (var h in Grips(mark))
            dc.DrawEllipse(Brushes.White, new Pen(blue, 1.75 * Unit), h, 4.5 * Unit, 4.5 * Unit);
    }

    internal void StartGesture(Point p, int clicks = 1)
    {
        _lastProperty = null;
        _down = _previous = Within(p);
        if (_crop != null)
        {
            _drag = Drag.Crop;
            _crop.Start(_down, Unit);
            return;
        }
        if (_tool == "select")
        {
            _handle = HandleAt(_down);
            if (_handle < 0) _selected = HitMark(_down);
            if (HasSelection)
            {
                if (clicks > 1 && SelectedTool == "text")
                {
                    StartText(_scene.Marks[_selected], _selected);
                    return;
                }
                _drag = _handle < 0 ? Drag.Move : Drag.Resize;
            }
            Notify();
            return;
        }
        _selected = -1;
        if (_tool == "eraser")
        {
            _drag = Drag.Erase;
            Erase(_down);
        }
        else if (_tool == "text")
        {
            var hit = HitMark(_down);
            if (hit >= 0 && _scene.Marks[hit].Kind == "text") StartText(_scene.Marks[hit], hit);
            else
            {
                var a = new Point(Math.Min(_down.X, Math.Max(0, Width - StyleForTool.TextSize)),
                    Math.Min(_down.Y, Math.Max(0, Height - 1.4 * StyleForTool.TextSize)));
                StartText(new Annotation("text", a, a, StyleForTool), -1);
            }
            return;
        }
        else
        {
            _drag = Drag.Draw;
            _working = new Annotation(_tool, _down, _down, StyleForTool);
            if (_tool is "pen" or "highlighter")
            {
                _trail.Add(_down);
                _working = _working with { Trail = _trail };
            }
        }
        InvalidateVisual();
    }

    private void Erase(Point p)
    {
        // Interpolate sparse mouse events so a fast swipe still erases thin strokes.
        var steps = Math.Max(1, (int)Math.Ceiling((p - _previous).Length / (5 * Unit)));
        for (int i = 1; i <= steps; i++)
        {
            var hit = HitMark(_previous + (p - _previous) * ((double)i / steps));
            if (hit >= 0) _erased.Add(hit);
        }
    }

    internal void ContinueGesture(Point p)
    {
        p = Within(p);
        switch (_drag)
        {
            case Drag.None: return;
            case Drag.Crop:
                _crop?.Drag(p);
                _previous = p;
                Notify();
                return;
            case Drag.Erase:
                if (p != _previous) Erase(p);
                break;
            case Drag.Draw:
                if (_trail.Count > 0 && (p - _trail[^1]).Length >= .4 * Unit) _trail.Add(p);
                _working = _working! with { A = _down, B = p };
                if (_working.Kind == "mosaic" && p != _down) _working = SnapMask(_working);
                break;
            case Drag.Move:
                var delta = p - _down;
                if (SelectedTool == "mosaic")
                    delta = new Vector(Math.Round(delta.X), Math.Round(delta.Y));
                _working = _scene.Marks[_selected].Transform(new Matrix(1, 0, 0, 1, delta.X, delta.Y));
                break;
            case Drag.Resize:
                var mark = _scene.Marks[_selected];
                var local = mark.Local(p);
                _working = mark.HasEndpoints
                    ? _handle == 0 ? mark with { A = local } : mark with { B = local }
                    : mark with { A = mark.Local(Grips(mark)[(_handle + 2) % 4]), B = local };
                if (mark.Kind == "mosaic") _working = SnapMask(_working);
                break;
        }
        _previous = p;
        InvalidateVisual();
    }

    internal void EndGesture(Point p)
    {
        if (_drag == Drag.None) return;
        if (Within(p) != _previous) ContinueGesture(p);
        Scene? next = null;
        if (_drag == Drag.Draw && _working != null)
        {
            var mark = _working;
            if (_trail.Count != 0) mark = mark with { Trail = _trail.ToArray() };
            if (_trail.Count != 0 || (mark.HasEndpoints && mark.A != mark.B) ||
                (mark.HasArea && mark.A.X != mark.B.X && mark.A.Y != mark.B.Y))
                next = _scene with { Marks = _scene.Marks.Append(mark).ToArray() };
        }
        if (_drag == Drag.Erase && _erased.Count > 0)
            next = _scene with { Marks = _scene.Marks.Where((_, i) => !_erased.Contains(i)).ToArray() };
        if (_drag is Drag.Move or Drag.Resize && _working != null && _working != _scene.Marks[_selected])
            next = Replace(_selected, _working);
        ResetGesture();
        if (next != null) Push(next, _selected);
        else InvalidateVisual();
    }

    private void ResetGesture()
    {
        _working = null;
        _trail.Clear();
        _erased.Clear();
        _drag = Drag.None;
    }

    private void CancelGesture()
    {
        if (_drag == Drag.Crop) _crop?.CancelDrag();
        ResetGesture();
        Notify();
    }

    private void StopGesture()
    {
        if (_drag == Drag.None) return;
        ResetGesture();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void StartText(Annotation mark, int index)
    {
        _typing = mark;
        _editing = index;
        _input = new TextBox
        {
            Text = mark.Text,
            FontFamily = Annotation.TextFont,
            FontSize = mark.Style.TextSize,
            Foreground = new SolidColorBrush(mark.Style.Ink),
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Color.FromArgb(95, 18, 25, 35)),
            CaretBrush = Brushes.White,
            MinWidth = 32,
            Padding = new Thickness(0),
            AcceptsReturn = true,
            FocusVisualStyle = null,
            VerticalContentAlignment = VerticalAlignment.Top
        };
        var pose = mark.Pose;
        var anchor = pose.Transform(mark.A);
        pose.OffsetX = pose.OffsetY = 0;
        InputMethod.SetIsInputMethodEnabled(_input, true);
        _input.RenderTransform = new MatrixTransform(pose);
        SetLeft(_input, anchor.X);
        SetTop(_input, anchor.Y);
        _input.PreviewKeyDown += TextKey;
        _input.LostKeyboardFocus += TextBlur;
        Children.Add(_input);
        _input.Focus();
        _input?.SelectAll();
        Notify();
    }

    private void TextBlur(object sender, KeyboardFocusChangedEventArgs e) => CommitText();
    private void TextKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) CancelText();
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) CommitText();
        else return;
        e.Handled = true;
        Focus();
    }

    public void CommitText() => EndText(true);
    public void CancelText() => EndText(false);

    private void EndText(bool accept)
    {
        if (_input == null || _typing == null) return;
        var box = _input;
        var mark = _typing with { Text = box.Text };
        int index = _editing;
        _input = null;
        _typing = null;
        _editing = -1;
        box.LostKeyboardFocus -= TextBlur;
        box.PreviewKeyDown -= TextKey;
        Children.Remove(box);
        if (!accept || (index >= 0 && mark.Text == _scene.Marks[index].Text)) { Notify(); return; }
        if (string.IsNullOrWhiteSpace(mark.Text))
        {
            if (index >= 0) Push(_scene with { Marks = _scene.Marks.Where((_, i) => i != index).ToArray() });
            else Notify();
        }
        else if (index < 0) Push(_scene with { Marks = _scene.Marks.Append(mark).ToArray() });
        else Push(Replace(index, mark), _tool == "select" ? index : -1);
    }
}
