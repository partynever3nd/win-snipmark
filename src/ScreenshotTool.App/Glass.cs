using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Input;

namespace ScreenshotTool.App;

internal static class Glass
{
    internal static readonly FontFamily Font = new("Segoe UI Variable, Microsoft YaHei UI");
    internal static SolidColorBrush ColorBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
    internal static readonly Brush Accent = ColorBrush("#0A84FF"), White = Brushes.White,
        Hint = ColorBrush("#C6D2E1"), Soft = ColorBrush("#25FFFFFF"), Hover = ColorBrush("#38FFFFFF");

    public static TextBlock Label(string caption, double size = 14, Brush? color = null) =>
        new()
        {
            Text = caption,
            Foreground = color ?? White,
            FontFamily = Font,
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.Medium
        };

    private static readonly ControlTemplate Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
          <Border Background="{TemplateBinding Background}" CornerRadius="26" Padding="{TemplateBinding Padding}" Name="B">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="B" Property="Opacity" Value=".35"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="B" Property="BorderBrush" Value="#66FAFFFF"/><Setter TargetName="B" Property="BorderThickness" Value="1"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    public static Button Button(string label, Action action, string? icon = null, string? tip = null,
                                double width = 0, double height = 40, bool primary = false, bool motion = true)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (icon != null)
        {
            content.Children.Add(new Path
            {
                Stroke = White,
                StrokeThickness = 1.75,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Data = Geometry.Parse(Icons.Data(icon)),
                Width = 20,
                Height = 20,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        if (label != "")
        {
            var text = Label(label, 15);
            if (icon != null) text.Margin = new Thickness(8, 0, 0, 0);
            content.Children.Add(text);
        }
        var scale = new ScaleTransform();
        var b = new Button
        {
            Template = Template,
            Background = primary ? Accent : Brushes.Transparent,
            Cursor = Cursors.Hand,
            Content = content,
            Height = height,
            ToolTip = tip,
            Margin = new Thickness(1, 0, 1, 0),
            Padding = new Thickness(width > 0 ? 0 : 14, 0, width > 0 ? 0 : 14, 0),
            RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = scale
        };
        if (width > 0) b.Width = width;
        System.Windows.Automation.AutomationProperties.SetName(b, tip ?? label);
        ToolTipService.SetInitialShowDelay(b, 360);
        void State()
        {
            b.Background = b.IsMouseOver && icon == "cancel" ? ColorBrush("#E54D52")
                : primary ? (b.IsMouseOver ? ColorBrush("#2696FF") : Accent)
                : Equals(b.Tag, true) ? ColorBrush("#604896FA") : b.IsMouseOver ? Hover : Brushes.Transparent;
            if (!motion) return;
            var anim = new DoubleAnimation(b.IsPressed ? .96 : 1, TimeSpan.FromMilliseconds(80));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
        }
        b.MouseEnter += (_, _) => State();
        b.MouseLeave += (_, _) => State();
        b.PreviewMouseDown += (_, _) => { if (motion) b.Dispatcher.InvokeAsync(State); };
        b.PreviewMouseUp += (_, _) => { if (motion) b.Dispatcher.InvokeAsync(State); };
        b.Click += (_, _) => action();
        return b;
    }

    public static Border Capsule(UIElement child, double padding, bool glass, bool bright = false, double? radius = null)
    {
        var light = new RadialGradientBrush(Color.FromArgb(35, 255, 255, 255), Colors.Transparent)
        { RadiusX = .3, RadiusY = 1.3, Center = new Point(.15, 0), GradientOrigin = new Point(.15, 0) };
        var inner = new Border
        {
            Background = glass ? light : null,
            Padding = new Thickness(padding - 1),
            Child = child
        };
        var border = new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = new LinearGradientBrush(Color.FromArgb(148, 255, 255, 255), Color.FromArgb(38, 255, 255, 255), 80),
            Background = glass ? new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(bright ? "#BE293547" : "#94384051"),
                (Color)ColorConverter.ConvertFromString(bright ? "#D3131C2D" : "#A5111623"), 88)
                : ColorBrush("#232A37"),
            Child = inner,
            Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Direction = 270, Opacity = .22 }
        };
        // WPF clamps an oversized radius independently on each axis. Match the
        // outer edge, stroke centre and inner highlight to one circular end cap.
        border.SizeChanged += (_, e) =>
        {
            double half = Math.Min(e.NewSize.Width, e.NewSize.Height) / 2;
            double edge = Math.Min(half, radius ?? half);
            double stroke = border.BorderThickness.Top;
            border.CornerRadius = new CornerRadius(Math.Max(0, edge - stroke / 2));
            inner.CornerRadius = new CornerRadius(Math.Max(0, edge - stroke));
        };
        if (glass) border.MouseMove += (_, e) =>
        {
            var p = e.GetPosition(border);
            light.Center = light.GradientOrigin = new Point(p.X / Math.Max(1, border.ActualWidth), p.Y / Math.Max(1, border.ActualHeight));
        };
        return border;
    }

    public static StackPanel Row() => new() { Orientation = Orientation.Horizontal };
    public static Border Divider() => new() { Width = 1, Height = 23, Background = Hover, Margin = new Thickness(8, 0, 8, 0) };
}

internal static class Icons
{
    public static string Data(string key) => key switch
    {
        "select" => "M4,2 L20,13 12,14 8,21 Z",
        "pen" => "M3,21 L4,15 16,3 Q18,1 20,3 Q22,5 20,7 L8,19 Z M14,5 L18,9 M4,15 L8,19",
        "highlighter" => "M5,16 L13,5 15,4 20,9 19,11 9,19 Z M5,16 L3,20 8,19 M12,8 L17,13 M2,22 H18",
        "eraser" => "M3,14 L14,3 Q15,2 16,3 L21,8 Q22,9 21,10 L10,21 H8 L3,16 Q2,15 3,14 Z M8,9 L16,16 M10,21 H22",
        "arrow" => "M3,21 L20,4 M8,4 H20 V16",
        "rectangle" => "M5,4 H19 Q22,4 22,7 V17 Q22,20 19,20 H5 Q2,20 2,17 V7 Q2,4 5,4 Z",
        "ellipse" => "M2,12 A10,10 0 1 0 22,12 A10,10 0 1 0 2,12",
        "line" => "M3,20 L21,4",
        "triangle" => "M12,3 L22,21 H2 Z",
        "text" => "M3,7 V3 H21 V7 M12,3 V21 M8,21 H16",
        "mosaic" => "M3,3 H9 V9 H3 Z M15,3 H21 V9 H15 Z M9,9 H15 V15 H9 Z M3,15 H9 V21 H3 Z M15,15 H21 V21 H15 Z",
        "crop" => "M6,2 V16 Q6,18 8,18 H22 M2,6 H16 Q18,6 18,8 V22",
        "rotate" => "M8,4 H15 A6,6 0 0 1 21,10 M11,1 L8,4 11,7 M3,11 H14 V21 H3 Z",
        "ocr" => "M3,8 V4 H8 M16,4 H21 V8 M3,16 V20 H8 M16,20 H21 V16 M7,9 H17 M7,12 H17 M7,15 H13",
        "undo" => "M8,4 L2,10 8,16 M2,10 H14 Q21,10 21,18",
        "redo" => "M16,4 L22,10 16,16 M22,10 H10 Q3,10 3,18",
        "plus" => "M3,12 H21 M12,3 V21",
        "minus" => "M3,12 H21",
        "cancel" => "M5,5 L19,19 M5,19 L19,5",
        "copy" => "M8,8 H21 V21 H8 Z M4,16 H3 V3 H16 V4",
        "save" => "M12,2 V15 M7,10 L12,15 17,10 M3,15 V20 Q3,21 4,21 H20 Q21,21 21,20 V15",
        "again" => "M2,4 V10 H8 M2,10 A9,9 0 1 1 4,18",
        _ => "M3,12 L9,18 21,5"
    };
}
