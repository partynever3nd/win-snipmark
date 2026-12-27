using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.Windows;

namespace ScreenshotTool.App;

/// <summary>Separate presentation layer. Neither the highlights nor corrections touch the image.</summary>
public sealed class OcrOverlay : Grid
{
    private static readonly Brush Normal = Tint(50);
    private static readonly Brush Selected = Tint(134);
    private readonly CancellationTokenSource _cancellation = new();
    private readonly BitmapSource _image;
    private readonly HashSet<int> _selected = new();
    private IReadOnlyList<RecognizedWord> _words = Array.Empty<RecognizedWord>();
    private string? _correctedText;
    private Point _origin;
    private int _anchor = -1;
    private Rect _marquee = Rect.Empty;
    private bool _finished;
    private string? _problem;
    private bool _stopped;
    internal Func<BitmapSource, CancellationToken, Task<IReadOnlyList<RecognizedWord>>> ReadWords { get; init; } = OcrReader.ReadAsync;
    public event Action<string>? Status;

    public OcrOverlay(BitmapSource image)
    {
        _image = image;
        Width = image.PixelWidth;
        Height = image.PixelHeight;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        Cursor = Cursors.IBeam;
        Focusable = true;
        Loaded += Start;
        Unloaded += (_, _) => Stop();
    }

    private static Brush Tint(byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, 35, 143, 255));
        brush.Freeze();
        return brush;
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        Loaded -= Start;
        if (_stopped) return;
        var token = _cancellation.Token;
        Status?.Invoke("正在本机识别文字…");
        try
        {
            var result = await ReadWords(_image, token);
            if (_stopped) return;
            _words = result;
            _finished = true;
            InvalidateVisual();
            _problem = result.Count == 0 ? "未找到文字，请尝试重新截取" : null;
            Status?.Invoke(_problem ?? "点选文字或拖动选择 · Ctrl+C 复制");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (_stopped) return;
            _finished = true;
            _problem = e is InvalidOperationException ? e.Message : "文字识别失败，请检查本机 OCR 语言组件";
            Status?.Invoke(_problem);
        }
    }

    public void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _cancellation.Cancel();
        _cancellation.Dispose();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        for (int i = 0; i < _words.Count; i++)
        {
            var rect = _words[i].Bounds;
            rect.Inflate(1, 1.5);
            dc.DrawRoundedRectangle(_selected.Contains(i) ? Selected : Normal, null, rect, 2, 2);
        }
        if (!_marquee.IsEmpty)
            dc.DrawRectangle(Normal, new Pen(Selected, 1), _marquee);
    }

    private int IndexAt(Point p)
    {
        for (int i = 0; i < _words.Count; i++)
        {
            var bounds = _words[i].Bounds;
            bounds.Inflate(1, 1.5);
            if (bounds.Contains(p)) return i;
        }
        return -1;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_stopped || _words.Count == 0 || Keyboard.IsKeyDown(Key.Space)) return;
        Focus();
        _origin = e.GetPosition(this);
        _anchor = IndexAt(_origin);
        _selected.Clear();
        if (_anchor >= 0) _selected.Add(_anchor);
        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(this);
        var end = IndexAt(point);
        _selected.Clear();
        if (_anchor >= 0 && end >= 0)
        {
            _marquee = Rect.Empty;
            for (int i = Math.Min(_anchor, end); i <= Math.Max(_anchor, end); i++) _selected.Add(i);
        }
        else
        {
            _marquee = new Rect(_origin, point);
            for (int i = 0; i < _words.Count; i++)
                if (_words[i].Bounds.IntersectsWith(_marquee)) _selected.Add(i);
        }
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _marquee = Rect.Empty;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.A) SelectAll();
        else if (e.Key == Key.C) CopyText();
        else return;
        e.Handled = true;
    }

    private bool HasWords()
    {
        if (_stopped) return false;
        if (_words.Count != 0) return true;
        Status?.Invoke(_problem ?? (_finished ? "没有可复制的文字" : "正在本机识别文字…"));
        return false;
    }

    public void SelectAll()
    {
        if (!HasWords()) return;
        for (int i = 0; i < _words.Count; i++) _selected.Add(i);
        InvalidateVisual();
    }

    private string FullText => _correctedText ?? OcrReader.JoinWords(_words);

    public void CopyText()
    {
        if (!HasWords()) return;
        var text = _selected.Count == 0 || _selected.Count == _words.Count
            ? FullText
            : OcrReader.JoinWords(_words.Where((_, i) => _selected.Contains(i)));
        Status?.Invoke(TryCopy(text));
    }

    private static string TryCopy(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "没有可复制的文字";
        try
        {
            Clipboard.SetText(text);
            return "已复制文字";
        }
        catch (ExternalException)
        {
            return "剪贴板忙，请重试";
        }
    }

    public void EditText()
    {
        if (!HasWords()) return;
        var dialog = new Window
        {
            Owner = Window.GetWindow(this),
            Title = "识别文字",
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brushes.Transparent,
            FontFamily = Glass.Font,
            Foreground = Brushes.White,
            Width = Math.Min(570, SystemParameters.WorkArea.Width),
            Height = Math.Min(420, SystemParameters.WorkArea.Height)
        };
        var layout = new DockPanel();
        dialog.Content = new Border
        {
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(22),
            Background = new SolidColorBrush(Color.FromArgb(250, 29, 34, 46)),
            BorderBrush = Tint(105),
            BorderThickness = new Thickness(1),
            Child = layout
        };
        var title = new TextBlock
        {
            Text = "识别文字",
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 14)
        };
        DockPanel.SetDock(title, Dock.Top);
        layout.Children.Add(title);
        var commands = new DockPanel { Margin = new Thickness(0, 18, 0, 0) };
        DockPanel.SetDock(commands, Dock.Bottom);
        layout.Children.Add(commands);
        var text = new TextBox
        {
            Text = FullText,
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            Background = Brushes.Transparent,
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0),
            SelectionBrush = Brushes.DodgerBlue,
            Padding = new Thickness(10)
        };
        layout.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(16, 20, 29)),
            CornerRadius = new CornerRadius(10),
            Child = text
        });
        var info = new TextBlock
        {
            Text = "修改仅用于文字复制",
            Foreground = Brushes.LightSteelBlue,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        };
        AddButton("完成", true, () =>
        {
            _correctedText = text.Text;
            _selected.Clear();
            InvalidateVisual();
            dialog.Close();
        });
        AddButton("复制全文", false, () => info.Text = TryCopy(text.Text));
        commands.Children.Add(info);
        dialog.Loaded += (_, _) => text.Focus();
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            dialog.Close();
        };
        dialog.ShowDialog();

        void AddButton(string label, bool primary, Action click)
        {
            var button = Glass.Button(label, click, primary: primary, motion: false);
            button.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(button, Dock.Right);
            commands.Children.Add(button);
        }
    }
}
