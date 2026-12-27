using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using ScreenshotTool.Core;
using ScreenshotTool.Windows;
using Forms = System.Windows.Forms;

namespace ScreenshotTool.App;

internal sealed partial class EditorWindow : Window
{
    private readonly Preferences prefs;
    private readonly EditSurface surface;
    private readonly Grid root = new(), imageHost = new();
    private readonly Canvas viewport = new() { Background = Brushes.Transparent, ClipToBounds = true };
    private readonly TextBlock dimensions = Glass.Label("", 13, Glass.Hint);
    private readonly TextBlock status = Glass.Label("", 14);
    private readonly ScaleTransform scale = new();
    private readonly RotateTransform spin = new();
    private readonly TranslateTransform fly = new();
    private readonly Border shadow = new()
    {
        Background = Brushes.Black,
        Opacity = .65,
        Effect = new DropShadowEffect { BlurRadius = 25, ShadowDepth = 9, Opacity = .6 }
    };
    private readonly Int32Rect selection;
    private System.Drawing.Rectangle screen;
    private bool _displayUpdatePending;
    private readonly bool bright;
    private readonly GlassLens? lens;
    private double zoom = 1, previousW, previousH;
    private Vector pan;
    private Point? drag;
    private OcrOverlay? ocr;
    private bool outputting;
    private BitmapSource? pendingCopy;
    internal Action<BitmapSource> CopyImage { get; init; } = ImageOutput.Copy;
    public bool Recapture { get; private set; }
    public bool RecognizeAgain { get; private set; }
    private bool Cropping => surface.Tool == "crop";
    private double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;

    public EditorWindow(BitmapSource image, BitmapSource frame, Int32Rect desktop, Int32Rect selected,
                        Preferences settings, bool recognize)
    {
        prefs = settings;
        selection = selected;
        screen = Forms.Screen.FromRectangle(new System.Drawing.Rectangle(
            selected.X, selected.Y, selected.Width, selected.Height)).Bounds;
        Title = "截屏编辑";
        // Only the inline editor accepts IME composition. Otherwise a single letter
        // such as R can enter the active Chinese input method instead of reselecting.
        InputMethod.SetIsInputMethodEnabled(this, false);
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        Background = Glass.ColorBrush("#141927");
        Content = root;

        var local = new Int32Rect(screen.X - desktop.X, screen.Y - desktop.Y, screen.Width, screen.Height);
        var back = local.X >= 0 && local.Y >= 0 && local.X + local.Width <= frame.PixelWidth &&
            local.Y + local.Height <= frame.PixelHeight ? new CroppedBitmap(frame, local) : frame;
        var factor = Math.Min(1, 640d / Math.Max(back.PixelWidth, back.PixelHeight));
        var preview = new WriteableBitmap(new TransformedBitmap(back, new ScaleTransform(factor, factor)));
        preview.Freeze();
        var pixel = new byte[4];
        new FormatConvertedBitmap(new TransformedBitmap(preview, new ScaleTransform(1d / preview.PixelWidth, 1d / preview.PixelHeight)),
            PixelFormats.Bgr32, null, 0).CopyPixels(pixel, 4, 0);
        bright = pixel[0] + pixel[1] * 3 + pixel[2] > 650;
        if (prefs.Glass) lens = new GlassLens(preview, root, bright);
        var backdrop = new Image { Source = Soften(preview), Stretch = Stretch.Fill };
        if (prefs.Animate) root.Children.Add(new Image { Source = preview, Stretch = Stretch.Fill });
        root.Children.Add(backdrop);
        root.Children.Add(new Border
        {
            Background = new RadialGradientBrush(
            Color.FromArgb((byte)(bright ? 90 : 58), 4, 8, 18), Color.FromArgb(158, 4, 9, 23))
            { RadiusX = .75, RadiusY = .75 }
        });
        surface = new EditSurface(image) { ThicknessValue = prefs.PenWidth };
        try { surface.Ink = (Color)ColorConverter.ConvertFromString(prefs.Ink); }
        catch { surface.Ink = Colors.OrangeRed; }
        imageHost.Children.Add(surface);
        RenderOptions.SetBitmapScalingMode(imageHost, BitmapScalingMode.HighQuality);
        imageHost.RenderTransform = new TransformGroup { Children = { spin, scale, fly } };
        viewport.Children.Add(shadow);
        viewport.Children.Add(imageHost);
        root.Children.Add(viewport);
        BuildChrome();
        surface.Changed += Changed;
        Changed();
        PreviewMouseDown += (_, e) =>
        {
            if (!options.IsMouseOver && !bars.IsMouseOver) HideOptions();
        };

        SourceInitialized += (_, _) =>
        {
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnDisplayMessage);
            Position();
            ComponentDispatcher.ThreadFilterMessage += FilterReselect;
        };
        Loaded += (_, _) =>
        {
            Position();
            if (ShowActivated) { Activate(); surface.Focus(); }
            root.UpdateLayout();
            Fit();
            Changed();
            if (recognize) EnterOcr();
            if (prefs.Animate)
            {
                backdrop.BeginAnimation(OpacityProperty, Tween(0, 1, 200));
                var origin = viewport.TranslatePoint(new Point(), root);
                var fromX = (selection.X - screen.X) / Dpi - origin.X - Canvas.GetLeft(imageHost);
                var fromY = (selection.Y - screen.Y) / Dpi - origin.Y - Canvas.GetTop(imageHost);
                fly.BeginAnimation(TranslateTransform.XProperty, Tween(fromX, 0, 240));
                fly.BeginAnimation(TranslateTransform.YProperty, Tween(fromY, 0, 240));
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, Tween(1 / Dpi, scale.ScaleX, 240));
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, Tween(1 / Dpi, scale.ScaleY, 240));
                var offset = new TranslateTransform();
                bars.RenderTransform = offset;
                offset.BeginAnimation(TranslateTransform.YProperty, Tween(24, 0, 260));
                bars.BeginAnimation(OpacityProperty, Tween(0, 1, 225));
            }
        };
        Closed += (_, _) =>
        {
            ComponentDispatcher.ThreadFilterMessage -= FilterReselect;
            ocr?.Stop();
        };
        viewport.SizeChanged += (_, _) => Fit();
        viewport.PreviewMouseWheel += (_, e) =>
        {
            Zoom(e.Delta > 0 ? 1.15 : 1 / 1.15, e.GetPosition(viewport));
            e.Handled = true;
        };
        viewport.PreviewMouseDown += (_, e) =>
        {
            HideOptions();
            if (!Keyboard.IsKeyDown(Key.Space) && e.ChangedButton != MouseButton.Middle) return;
            drag = e.GetPosition(viewport);
            viewport.CaptureMouse();
            viewport.ForceCursor = true;
            viewport.Cursor = Cursors.ScrollAll;
            e.Handled = true;
        };
        viewport.PreviewMouseMove += (_, e) =>
        {
            if (drag is not Point last) return;
            var current = e.GetPosition(viewport);
            pan += current - last;
            drag = current;
            LayoutImage();
            e.Handled = true;
        };
        viewport.PreviewMouseUp += (_, e) =>
        {
            if (drag is null) return;
            viewport.ReleaseMouseCapture();
            e.Handled = true;
        };
        viewport.LostMouseCapture += (_, _) => { drag = null; viewport.ForceCursor = false; viewport.Cursor = null; };
    }

    // Blur at thumbnail resolution once, then animate only opacity. Extend the
    // edges by reflection so the blurred frame stays opaque at all four corners.
    internal static BitmapSource Soften(BitmapSource preview)
    {
        int w = preview.PixelWidth, h = preview.PixelHeight;
        const int pad = 18;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var brush = new ImageBrush(preview)
            {
                TileMode = TileMode.FlipXY,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0, 0, w, h)
            };
            dc.DrawRectangle(brush, null, new Rect(-pad, -pad, w + pad * 2, h + pad * 2));
        }
        visual.Effect = new BlurEffect { Radius = 14, KernelType = KernelType.Gaussian };
        var result = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }

    private nint OnDisplayMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int DisplayChange = 0x007E, DpiChange = 0x02E0;
        if (message is not (DisplayChange or DpiChange) || _displayUpdatePending) return 0;
        _displayUpdatePending = true;
        // Allow WPF to finish changing DPI before restoring physical bounds.
        // Only move the editor; never recapture or replace the user's document.
        Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (!IsVisible) return;
                screen = Forms.Screen.FromRectangle(screen).Bounds;
                Position();
                root.UpdateLayout();
                Fit();
            }
            finally { _displayUpdatePending = false; }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
        return 0;
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    private void Position() => SetWindowPos(new WindowInteropHelper(this).Handle, Topmost ? -1 : -2,
        screen.X, screen.Y, screen.Width, screen.Height, ShowActivated ? 0u : 0x10u);
    private static DoubleAnimation Tween(double from, double to, int ms) => new(from, to, TimeSpan.FromMilliseconds(ms))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop
    };

    private void Fit()
    {
        if (viewport.ActualWidth < 1 || viewport.ActualHeight < 1) return;
        zoom = FitZoom(viewport.RenderSize, new Size(surface.Width, surface.Height), Dpi);
        pan = default;
        LayoutImage();
    }

    internal static double FitZoom(Size viewportSize, Size pixels, double dpi) =>
        Math.Min(1, dpi * Math.Min(Math.Max(1, viewportSize.Width - 32) / pixels.Width,
            Math.Max(1, viewportSize.Height - 32) / pixels.Height));

    private void Zoom(double factor, Point? center = null)
    {
        double old = zoom;
        zoom = Math.Clamp(zoom * factor, Math.Min(old, .01), 32);
        var mouse = (center ?? new Point(viewport.ActualWidth / 2, viewport.ActualHeight / 2))
            - new Point(viewport.ActualWidth / 2, viewport.ActualHeight / 2);
        pan = mouse - (mouse - pan) * (zoom / old);
        LayoutImage();
    }

    private void LayoutImage()
    {
        if (viewport.ActualWidth <= 0 || zoom <= 0) return;
        var s = zoom / Dpi;
        surface.ViewScale = s;
        surface.InvalidateVisual();
        var width = surface.Width * s;
        var height = surface.Height * s;
        double left = Math.Round(((viewport.ActualWidth - width) / 2 + pan.X) * Dpi) / Dpi;
        double top = Math.Round(((viewport.ActualHeight - height) / 2 + pan.Y) * Dpi) / Dpi;
        left = Math.Clamp(left, Math.Min(0, 30 - width), Math.Max(0, viewport.ActualWidth - 30));
        top = Math.Clamp(top, Math.Min(0, 30 - height), Math.Max(0, viewport.ActualHeight - 30));
        pan = new Vector(left - (viewport.ActualWidth - width) / 2, top - (viewport.ActualHeight - height) / 2);
        Canvas.SetLeft(imageHost, left);
        Canvas.SetTop(imageHost, top);
        Canvas.SetLeft(shadow, left);
        Canvas.SetTop(shadow, top);
        shadow.Width = width;
        shadow.Height = height;
        imageHost.Width = surface.Width;
        imageHost.Height = surface.Height;
        scale.ScaleX = scale.ScaleY = s;
        spin.CenterX = surface.Width / 2;
        spin.CenterY = surface.Height / 2;
        percent.Text = zoom.ToString("P0").Replace(" ", "");
    }

    private void Changed()
    {
        if (surface.Tool == "select" && !surface.HasSelection && options.Visibility == Visibility.Visible)
            HideOptions();
        pendingCopy = null;
        if (previousW != surface.Width || previousH != surface.Height)
        {
            previousW = surface.Width;
            previousH = surface.Height;
            Fit();
        }
        var r = surface.CropRect;
        dimensions.Text = $"{r.Width} × {r.Height} px";
        undo.IsEnabled = surface.CanUndo && !Cropping && ocr == null;
        redo.IsEnabled = surface.CanRedo && !Cropping && ocr == null;
        styleSelected.Visibility = surface.Tool == "select" && surface.HasSelection && surface.SelectedTool != "mosaic"
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtons();
    }

    private void Rotate()
    {
        HideOptions();
        surface.Rotate();
        if (prefs.Animate) spin.BeginAnimation(RotateTransform.AngleProperty, Tween(-90, 0, 250));
    }

    private void EnterOcr()
    {
        HideOptions();
        surface.Tool = "select";
        surface.ClearSelection();
        ocr = new OcrOverlay(surface.Export());
        ocr.Status += message => status.Text = message;
        imageHost.Children.Add(ocr);
        ShowTools(ocrTools);
        Changed();
        ocr.Focus();
    }

    private void FinishMode(bool apply)
    {
        if (ocr != null)
        {
            ocr.Stop();
            imageHost.Children.Remove(ocr);
            ocr = null;
        }
        else if (Cropping)
        {
            if (apply) surface.ApplyCrop();
            else surface.CancelCrop();
        }
        status.Text = "";
        ShowTools(normalTools);
        Changed();
        surface.Focus();
    }

    private void Again()
    {
        Recapture = true;
        RecognizeAgain = ocr != null;
        Close();
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint VirtualKey(uint scan, uint mapType);

    private void FilterReselect(ref MSG message, ref bool handled)
    {
        const int keyDown = 0x100, imeKey = 0xe5, letterR = 0x52;
        if (handled || message.message != keyDown || message.hwnd != new WindowInteropHelper(this).Handle
            || outputting || surface.IsTextEditing || Keyboard.FocusedElement is TextBox
            || Keyboard.Modifiers != ModifierKeys.None) return;
        // A Chinese IME can replace the virtual key with VK_PROCESSKEY before
        // WPF raises PreviewKeyDown. Resolve its scan code only for this HWND.
        int key = (int)message.wParam;
        if (key == imeKey) key = (int)VirtualKey(((uint)message.lParam >> 16) & 255, 1);
        if (key != letterR) return;
        handled = true;
        if (((long)message.lParam & (1L << 30)) == 0) Again();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (surface.IsTextEditing || Keyboard.FocusedElement is TextBox) return;
        var modifiers = Keyboard.Modifiers;
        if (outputting) { e.Handled = true; return; }
        if (e.Key == Key.Escape)
        {
            if (options.Visibility == Visibility.Visible) HideOptions();
            else if (Cropping || ocr != null) FinishMode(false);
            else Close();
        }
        else if (modifiers == ModifierKeys.Control && e.Key == Key.C)
        {
            if (ocr != null) ocr.CopyText();
            else Output(false);
        }
        else if (modifiers == ModifierKeys.Control && e.Key == Key.A && ocr != null) ocr.SelectAll();
        else if (modifiers == ModifierKeys.Control && e.Key == Key.Z && !Cropping && ocr == null) surface.Undo();
        else if ((modifiers == ModifierKeys.Control && e.Key == Key.Y ||
            modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z) && !Cropping && ocr == null) surface.Redo();
        else if (modifiers != ModifierKeys.None) return;
        else if (e.Key == Key.Enter)
        {
            if (Cropping || ocr != null) FinishMode(true);
            else Output(true);
        }
        else if (e.Key == Key.R || e.Key == Key.ImeProcessed && e.ImeProcessedKey == Key.R) Again();
        else if (e.Key == Key.Delete && !Cropping && ocr == null) surface.DeleteSelection();
        else if (e.Key == Key.Space) { /* reserved for panning */ }
        else return;
        e.Handled = true;
    }

    private async void Output(bool save)
    {
        if (outputting) return;
        outputting = true;
        try
        {
            HideOptions();
            if (Cropping) FinishMode(true);
            var image = surface.Export();
            var saved = false;
            if (save)
            {
                if (pendingCopy == null)
                {
                    prefs.Record(ImageOutput.Save(image, prefs));
                }
                else image = pendingCopy;
                saved = true;
            }
            try
            {
                if (!save || prefs.AutoCopy) CopyImage(image);
            }
            catch when (saved)
            {
                pendingCopy = image;
                status.Text = "已保存，剪贴板正忙。再次点击保存仅重试复制。";
                return;
            }
            if (prefs.Animate)
            {
                root.IsHitTestVisible = false;
                status.Text = save ? "✓  已保存" : "✓  已复制";
                imageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(.24, TimeSpan.FromMilliseconds(save ? 200 : 160)));
                await Task.Delay(save ? 200 : 160);
            }
            if (IsVisible) Close();
        }
        catch (Exception ex) { status.Text = "操作失败，请重试。" + ex.Message; }
        finally { outputting = false; }
    }
}
