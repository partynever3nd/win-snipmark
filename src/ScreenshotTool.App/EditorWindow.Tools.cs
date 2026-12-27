using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Forms = System.Windows.Forms;

namespace ScreenshotTool.App;

internal sealed partial class EditorWindow
{
    private readonly StackPanel bars = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel normalTools = Glass.Row(), cropTools = Glass.Row(), ocrTools = Glass.Row();
    private readonly TextBlock percent = Glass.Label("100%", 14);
    private readonly Dictionary<string, Button> tools = new();
    private readonly ContentControl options = new()
    {
        VerticalAlignment = VerticalAlignment.Bottom,
        HorizontalAlignment = HorizontalAlignment.Center,
        Visibility = Visibility.Collapsed
    };
    private Button undo = null!, redo = null!, styleSelected = null!;
    private readonly Border penDot = new()
    {
        Width = 6,
        Height = 6,
        CornerRadius = new CornerRadius(3),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 1)
    };
    private Border Plate(UIElement child, double pad = 6, double? radius = null)
    {
        var border = Glass.Capsule(child, pad, prefs.Glass, bright, radius);
        if (radius is null) lens?.Attach(border);
        return border;
    }

    private Button Btn(string label, Action click, string? icon = null, string? tip = null, double width = 0,
        double height = 40, bool primary = false) => Glass.Button(label, click, icon, tip, width, height, primary, prefs.Animate);

    private void BuildChrome()
    {
        viewport.Margin = new Thickness(18, 76, 18, 219);
        var upper = new Grid { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(26, 22, 26, 0) };
        var history = Glass.Row();
        undo = Btn("", () => surface.Undo(), "undo", "撤销  Ctrl+Z", 40, 36);
        redo = Btn("", () => surface.Redo(), "redo", "重做  Ctrl+Y", 40, 36);
        history.Children.Add(undo);
        history.Children.Add(redo);
        var box = Plate(history, 5);
        box.HorizontalAlignment = HorizontalAlignment.Left;
        upper.Children.Add(box);
        var zoomRow = Glass.Row();
        zoomRow.Children.Add(Btn("", () => Zoom(.8), "minus", "缩小", 38, 36));
        var toggle = Btn("", () => { if (Math.Abs(zoom - 1) < .001) Fit(); else { pan = default; Zoom(1 / zoom); } },
            tip: "实际大小 / 适应窗口", width: 66, height: 36);
        toggle.Content = percent;
        zoomRow.Children.Add(toggle);
        zoomRow.Children.Add(Btn("", () => Zoom(1.25), "plus", "放大", 38, 36));
        var zoomBox = Plate(zoomRow, 5);
        zoomBox.HorizontalAlignment = HorizontalAlignment.Right;
        upper.Children.Add(zoomBox);
        status.HorizontalAlignment = HorizontalAlignment.Center;
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        status.Margin = new Thickness(170, 0, 185, 0);
        upper.Children.Add(status);
        root.Children.Add(upper);

        dimensions.HorizontalAlignment = HorizontalAlignment.Center;
        dimensions.Margin = new Thickness(0, 0, 0, 15);
        bars.Children.Add(dimensions);
        var toolBox = new Grid();
        foreach (var row in new[] { normalTools, cropTools, ocrTools }) toolBox.Children.Add(row);
        void Add(string key, string tip, Action? action = null)
        {
            var b = Btn("", action ?? (() => Choose(key)), key, tip, 44, 40);
            tools.Add(key, b);
            if (key == "pen")
            {
                var icon = (UIElement)b.Content;
                b.Content = null;
                ((StackPanel)icon).HorizontalAlignment = HorizontalAlignment.Center;
                b.Content = new Grid { Width = 39, Height = 39, Children = { icon, penDot } };
                penDot.Background = new SolidColorBrush(surface.Ink);
            }
            normalTools.Children.Add(b);
        }
        Add("select", "选择与移动  ·  Delete 删除");
        Add("pen", "画笔");
        Add("highlighter", "荧光笔");
        Add("eraser", "橡皮擦");
        Add("arrow", "箭头");
        Add("rectangle", "图形");
        Add("text", "文字");
        Add("mosaic", "马赛克");
        styleSelected = Btn("样式", ShowOptions, tip: "修改选中标记的样式");
        normalTools.Children.Add(styleSelected);
        normalTools.Children.Add(Glass.Divider());
        Add("crop", "裁剪", () =>
        {
            HideOptions();
            surface.BeginCrop();
            ShowTools(cropTools);
            MarkRatio(0);
        });
        Add("rotate", "顺时针旋转 90°", Rotate);
        Add("ocr", "识别文字", EnterOcr);
        foreach (var (title, ratio) in new (string, double)[]{ ("自由",0),("原始",-1),("1:1",1),
            ("4:3",4d/3), ("16:9",16d/9), ("9:16",9d/16) })
        {
            int index = cropTools.Children.Count;
            cropTools.Children.Add(Btn(title, () =>
            {
                surface.SetCropRatio(ratio < 0 ? surface.Width / surface.Height : ratio);
                MarkRatio(index);
            }));
        }
        cropTools.Children.Add(Glass.Divider());
        cropTools.Children.Add(Btn("完成", () => FinishMode(true), primary: true));
        ocrTools.Children.Add(Btn("全选", () => ocr?.SelectAll(), tip: "Ctrl+A"));
        ocrTools.Children.Add(Btn("复制文字", () => ocr?.CopyText(), tip: "Ctrl+C"));
        ocrTools.Children.Add(Btn("查看全文", () => ocr?.EditText()));
        ocrTools.Children.Add(Glass.Divider());
        ocrTools.Children.Add(Btn("完成", () => FinishMode(true), primary: true));
        ShowTools(normalTools);
        var upperBar = Plate(toolBox, 8);
        upperBar.HorizontalAlignment = HorizontalAlignment.Center;
        bars.Children.Add(upperBar);

        var actions = Glass.Row();
        actions.Children.Add(Btn("取消", Close, "cancel", "放弃截图  Esc", 103, 50));
        actions.Children.Add(Btn("复制", () => Output(false), "copy", "复制图片并退出", 103, 50));
        actions.Children.Add(Btn("保存", () => Output(true), "save", "保存图片  Enter", 113, 50, true));
        actions.Children.Add(Btn("重截", Again, "again", "重新截屏  R", 103, 50));
        var bottom = Plate(actions, 9);
        bottom.Margin = new Thickness(0, 16, 0, 0);
        bottom.HorizontalAlignment = HorizontalAlignment.Center;
        bars.Children.Add(bottom);
        root.Children.Add(new Viewbox
        {
            Child = bars,
            StretchDirection = StretchDirection.DownOnly,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(16, 0, 16, 29),
            MaxHeight = 177
        });
        options.Margin = new Thickness(0, 0, 0, 185);
        root.Children.Add(options);
    }

    private void ShowTools(StackPanel active)
    {
        foreach (var row in new[] { normalTools, cropTools, ocrTools })
            row.Visibility = active == row ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MarkRatio(int index)
    {
        for (int i = 0; i < 6; i++) Highlight((Button)cropTools.Children[i], i == index);
    }

    private static void Highlight(Button b, bool active)
    {
        if (Equals(b.Tag, active)) return;
        b.Tag = active;
        b.Background = active ? Glass.ColorBrush("#604896FA") : Brushes.Transparent;
    }

    private static bool Shape(string kind) => kind is "rectangle" or "ellipse" or "line" or "triangle";
    private void UpdateButtons()
    {
        foreach (var (key, b) in tools)
            Highlight(b, key == surface.Tool || key == "rectangle" && Shape(surface.Tool));
    }

    private void Choose(string key)
    {
        var hide = options.Visibility == Visibility.Visible && key == surface.Tool;
        HideOptions();
        surface.Tool = key;
        if (!hide && key is not ("select" or "eraser" or "mosaic")) ShowOptions();
        surface.Focus();
    }

    private void HideOptions()
    {
        surface.EndStyleAdjustment();
        dimensions.Opacity = 1;
        options.Visibility = Visibility.Collapsed;
    }

    private void ShowOptions()
    {
        string kind = surface.SelectedTool ?? surface.Tool;
        var panel = new StackPanel { Width = 318, Margin = new Thickness(6, 2, 6, 2) };
        var preview = new StylePreview(surface, kind);
        panel.Children.Add(preview);
        var shapes = Glass.Row();
        if (Shape(kind) && surface.Tool != "select")
        {
            foreach (var (key, name) in new[] { ("rectangle", "矩形"), ("ellipse", "圆形"), ("line", "直线"), ("triangle", "三角形") })
            {
                var button = Btn("", () => { surface.Tool = key; ShowOptions(); }, key, name, 55);
                Highlight(button, kind == key);
                shapes.Children.Add(button);
            }
            panel.Children.Add(shapes);
        }
        if (kind is "rectangle" or "ellipse" or "triangle")
        {
            var fill = Btn(surface.Filled ? "已填充" : "填充", () => { surface.Filled = !surface.Filled; ShowOptions(); });
            Highlight(fill, surface.Filled);
            if (shapes.Parent != null) shapes.Children.Add(fill);
            else panel.Children.Add(fill);
        }
        var colors = Glass.Row();
        colors.HorizontalAlignment = HorizontalAlignment.Center;
        colors.Margin = new Thickness(0, 6, 0, 7);
        void SetInk(Color value)
        {
            surface.Ink = value;
            if (surface.Tool is not ("select" or "highlighter"))
            {
                prefs.Ink = value.ToString();
                penDot.Background = new SolidColorBrush(value);
            }
            ShowOptions();
        }
        bool matched = false;
        foreach (var hex in new[] { "#FF4D52", "#FF9633", "#FFD646", "#43D078", "#2A93FF", "#AF72FF", "#FFFFFF", "#15171C" })
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var button = Btn("", () => SetInk(color), tip: hex, width: 32, height: 34);
            matched |= surface.Ink == color;
            button.Content = new Border
            {
                BorderBrush = surface.Ink == color ? Glass.White : Brushes.Transparent,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(15),
                Padding = new Thickness(2),
                Child = new Ellipse { Width = 21, Height = 21, Fill = new SolidColorBrush(color) }
            };
            colors.Children.Add(button);
        }
        var more = Btn("", () =>
        {
            var old = surface.Ink;
            using var picker = new Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(old.R, old.G, old.B) };
            if (picker.ShowDialog() == Forms.DialogResult.OK)
                SetInk(Color.FromRgb(picker.Color.R, picker.Color.G, picker.Color.B));
        }, "plus", "自定义颜色", 32, 34);
        if (!matched) more.Background = new SolidColorBrush(surface.Ink);
        colors.Children.Add(more);
        panel.Children.Add(colors);

        void Slide(string name, double initial, double min, double max, string unit, Action<double> apply)
        {
            var row = Glass.Row();
            row.Margin = new Thickness(4, 6, 4, 6);
            var caption = Glass.Label(name, 13, Glass.Hint);
            caption.Width = 58;
            row.Children.Add(caption);
            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = initial,
                Width = 197,
                IsSnapToTickEnabled = true,
                TickFrequency = 1,
                IsMoveToPointEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            var read = Glass.Label($"{initial:0}{unit}", 13);
            read.Width = 53;
            read.TextAlignment = TextAlignment.Right;
            slider.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) =>
            {
                if (e.ChangedButton == MouseButton.Left) surface.BeginStyleAdjustment();
            }), true);
            slider.AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler((_, _) =>
                surface.EndStyleAdjustment()), true);
            slider.LostMouseCapture += (_, _) => surface.EndStyleAdjustment();
            slider.ValueChanged += (_, _) =>
            {
                apply(slider.Value);
                read.Text = $"{slider.Value:0}{unit}";
                preview.InvalidateVisual();
            };
            row.Children.Add(slider);
            row.Children.Add(read);
            panel.Children.Add(row);
        }
        if (kind == "text") Slide("字号", surface.FontSizeValue, 8, 160, " px", v => surface.FontSizeValue = v);
        else Slide("粗细", surface.ThicknessValue, 1, 80, " px", v =>
        {
            surface.ThicknessValue = v;
            if (surface.Tool is not ("select" or "highlighter")) prefs.PenWidth = v;
        });
        Slide("不透明度", surface.OpacityValue * 100, 1, kind == "highlighter" ? 60 : 100, "%", v => surface.OpacityValue = v / 100);
        var popup = Plate(panel, 14, 24);
        var opening = options.Visibility != Visibility.Visible;
        popup.Background = Glass.ColorBrush("#F0202838");
        options.Content = popup;
        // Follow the active button while keeping the palette inside the screen.
        var anchor = surface.Tool == "select" ? styleSelected : tools[Shape(kind) ? "rectangle" : kind];
        if (anchor.IsArrangeValid && anchor.ActualWidth > 0)
        {
            var x = anchor.TranslatePoint(new Point(anchor.ActualWidth / 2, 0), root).X;
            double limit = Math.Max(0, (root.ActualWidth - 358) / 2 - 12);
            options.RenderTransform = new TranslateTransform(Math.Clamp(x - root.ActualWidth / 2, -limit, limit), 0);
        }
        dimensions.Opacity = 0;
        options.Visibility = Visibility.Visible;
        if (prefs.Animate && opening) options.BeginAnimation(OpacityProperty, Tween(0, 1, 180));
    }
}
