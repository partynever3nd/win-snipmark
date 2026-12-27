using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;
using ScreenshotTool.Core;
using ScreenshotTool.Windows;

namespace ScreenshotTool.App;

public sealed class PreferencesWindow : Window
{
    private readonly Preferences initial, draft;
    private readonly Action<Preferences, bool> save;
    private readonly TextBlock error = Glass.Label("", 13, Glass.ColorBrush("#FFB2AB"));
    private readonly TextBlock sample = Glass.Label("", 12, Glass.Hint);
    private readonly TextBox capture, ocr, folder, pattern;
    private readonly CheckBox autoStart;
    private readonly ContentControl page = new();
    private readonly ContentControl footer = new();
    private readonly Button optionsTab, historyTab;
    private readonly ListBox history = new();
    private readonly ScrollViewer options;
    private readonly StackPanel optionsActions, historyActions;
    private bool viewingHistory;

    public PreferencesWindow(Preferences initial, bool showHistory, Action<Preferences, bool> save,
        string activeCapture, string activeOcr)
    {
        this.initial = initial;
        draft = initial.Clone();
        this.save = save;
        FontFamily = Glass.Font;
        Width = 650;
        Height = Math.Min(704, SystemParameters.WorkArea.Height - 32);
        MinWidth = 570;
        MinHeight = 410;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new LinearGradientBrush(Color.FromRgb(32, 45, 67), Color.FromRgb(15, 18, 28), 78);
        SourceInitialized += (_, _) =>
        {
            int enabled = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref enabled, sizeof(int));
        };

        var root = new DockPanel { Margin = new Thickness(24, 18, 24, 18) };
        var tabs = Glass.Row();
        optionsTab = Glass.Button("设置", () => Switch(false), width: 84, height: 36);
        historyTab = Glass.Button("已保存截图", () => Switch(true), width: 120, height: 36);
        tabs.Children.Add(optionsTab);
        tabs.Children.Add(historyTab);
        var header = new DockPanel { Margin = new Thickness(2, 0, 0, 16) };
        DockPanel.SetDock(tabs, Dock.Right);
        header.Children.Add(tabs);
        var heading = Glass.Label("Win SnipMark", 21);
        heading.FontWeight = FontWeights.SemiBold;
        header.Children.Add(heading);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        capture = Input("截屏快捷键", initial.CaptureKey);
        ocr = Input("文字识别快捷键", initial.OcrKey);
        folder = Input("保存目录", initial.Folder);
        pattern = Input("命名规则", initial.Pattern);
        autoStart = Toggle("开机时自动启动", Hotkeys.AutoStart);
        var hotkeys = new UniformGrid { Columns = 2 };
        var captureField = Field("截屏", capture);
        captureField.Margin = new Thickness(0, 0, 24, 8);
        hotkeys.Children.Add(captureField);
        hotkeys.Children.Add(Field("文字识别", ocr));
        var settings = new StackPanel { Margin = new Thickness(0, 0, 5, 0) };
        settings.Children.Add(Section("全局快捷键", hotkeys,
            Glass.Label($"当前生效　截屏 {activeCapture}　·　识别 {activeOcr}", 13, Glass.Hint),
            Glass.Label("未注册时请更换组合键并保存。也可以右键托盘图标开始截屏。", 12, Glass.Hint)));
        var location = new DockPanel();
        var browse = Glass.Button("浏览…", ChooseFolder, height: 36);
        DockPanel.SetDock(browse, Dock.Right);
        location.Children.Add(browse);
        location.Children.Add(folder);

        var output = Glass.Row();
        string[] formats = ["PNG", "JPG", "WebP"];
        void ChangeFormat(string format)
        {
            draft.Format = format;
            foreach (Button b in output.Children)
                MarkSelected(b, Equals(b.CommandParameter, format));
            UpdateSample();
        }
        foreach (var format in formats)
        {
            var b = Glass.Button(format, () => ChangeFormat(format), width: 76, height: 32);
            b.CommandParameter = format;
            output.Children.Add(b);
        }
        ChangeFormat(formats.FirstOrDefault(f => f.Equals(initial.Format, StringComparison.OrdinalIgnoreCase)) ?? "PNG");
        pattern.TextChanged += (_, _) => UpdateSample();
        sample.TextTrimming = TextTrimming.CharacterEllipsis;
        sample.Margin = new Thickness(94, 0, 0, 8);
        settings.Children.Add(Section("保存图片", Field("保存目录", location), Field("命名规则", pattern),
            sample, Field("图片格式", output),
            Toggle("保存后自动复制图片", initial.AutoCopy, value => draft.AutoCopy = value)));
        var switches = new UniformGrid { Columns = 2 };
        switches.Children.Add(autoStart);
        switches.Children.Add(Toggle("选区放大镜", initial.Magnifier, value => draft.Magnifier = value));
        switches.Children.Add(Toggle("界面动画", initial.Animate, value => draft.Animate = value));
        switches.Children.Add(Toggle("玻璃效果", initial.Glass, value => draft.Glass = value));
        switches.Children.Add(Toggle("低资源模式（重启生效）", initial.LowResourceMode, value => draft.LowResourceMode = value));
        settings.Children.Add(Section("启动与外观", switches,
            Glass.Label("低资源模式使用软件渲染。高分屏动画卡顿时可关闭，退出托盘后重新启动。", 12, Glass.Hint)));
        settings.Children.Add(Section("版本更新",
            Toggle("每天自动检查一次更新", initial.CheckForUpdates, value => draft.CheckForUpdates = value),
            Glass.Label("仅查询 GitHub 公开版本信息。不会上传截图或文字，也不会自动下载。", 12, Glass.Hint),
            Glass.Label("随时可右键托盘图标，选择「检查更新」。", 12, Glass.Hint)));
        options = new ScrollViewer { Content = settings, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        ConfigureHistory();
        optionsActions = Glass.Row();
        optionsActions.Children.Add(Glass.Button("取消", Close, width: 75));
        optionsActions.Children.Add(Glass.Button("保存设置", SaveChanges, width: 112, primary: true));
        historyActions = Glass.Row();
        historyActions.Children.Add(Glass.Button("打开所在文件夹", () => OpenSelected(true)));
        historyActions.Children.Add(Glass.Button("打开图片", () => OpenSelected(false), width: 112, primary: true));
        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Right);
        bottom.Children.Add(footer);
        error.TextWrapping = TextWrapping.Wrap;
        error.MaxHeight = 58;
        error.TextTrimming = TextTrimming.CharacterEllipsis;
        error.Margin = new Thickness(0, 0, 12, 0);
        bottom.Children.Add(error);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        page.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        page.VerticalContentAlignment = VerticalAlignment.Stretch;
        root.Children.Add(page);
        Content = root;
        Switch(showHistory);
    }

    private static Border Section(string title, params UIElement[] elements)
    {
        var panel = new StackPanel();
        var heading = Glass.Label(title, 15);
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0, 0, 0, 10);
        panel.Children.Add(heading);
        foreach (var element in elements) panel.Children.Add(element);
        return new Border
        {
            Child = panel,
            Background = Glass.ColorBrush("#0DFFFFFF"),
            BorderBrush = Glass.ColorBrush("#22FFFFFF"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(18, 14, 18, 14),
            Margin = new Thickness(0, 0, 0, 10)
        };
    }

    private static DockPanel Field(string label, UIElement field)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 6, 8) };
        var caption = Glass.Label(label, 14, Glass.Hint);
        caption.Width = 94;
        row.Children.Add(caption);
        row.Children.Add(field);
        return row;
    }

    private static readonly ControlTemplate InputTemplate = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="TextBox">
          <Border Name="Edge" CornerRadius="9" Background="#38000000" BorderBrush="#2DFFFFFF" BorderThickness="1">
            <ScrollViewer Name="PART_ContentHost" Margin="10,0"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsKeyboardFocused" Value="True">
              <Setter TargetName="Edge" Property="BorderBrush" Value="#66AFFF"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    private static TextBox Input(string label, string value)
    {
        var box = new TextBox
        {
            Template = InputTemplate,
            Height = 36,
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            Text = value,
            FontSize = 14,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        return box;
    }

    private static readonly ControlTemplate ToggleTemplate = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="CheckBox">
          <StackPanel Orientation="Horizontal" Background="Transparent">
            <Border Name="Track" Width="35" Height="21" CornerRadius="11" Background="#40FFFFFF" Padding="3">
              <Ellipse Name="Thumb" Fill="White" HorizontalAlignment="Left" Width="15"/>
            </Border>
            <ContentPresenter Margin="10,0,0,0" VerticalAlignment="Center"/>
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="Track" Property="Background" Value="#0A84FF"/>
              <Setter TargetName="Thumb" Property="HorizontalAlignment" Value="Right"/>
            </Trigger>
            <Trigger Property="IsMouseOver" Value="True">
              <Setter TargetName="Track" Property="Opacity" Value=".8"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    private static CheckBox Toggle(string caption, bool value, Action<bool>? update = null)
    {
        var check = new CheckBox
        {
            Template = ToggleTemplate,
            IsChecked = value,
            Content = caption,
            Cursor = Cursors.Hand,
            FontSize = 14,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 5, 0, 5)
        };
        check.Click += (_, _) => update?.Invoke(check.IsChecked == true);
        return check;
    }

    private static void MarkSelected(Button button, bool selected)
    {
        button.Tag = selected;
        button.Background = selected ? Glass.ColorBrush("#604896FA") : Brushes.Transparent;
    }

    private void UpdateSample()
    {
        draft.Pattern = pattern.Text.Trim();
        try
        {
            var file = draft.FileStem(DateTime.Now) + "." + draft.Format.ToLowerInvariant();
            sample.Text = $"预览  {file}     可用 {{date}}  {{time}}  {{ms}}";
        }
        catch (ArgumentException ex) { sample.Text = ex.Message; }
        sample.ToolTip = sample.Text;
    }

    private void ChooseFolder()
    {
        var picker = new OpenFolderDialog { Title = "选择截图保存目录" };
        if (Directory.Exists(folder.Text)) picker.InitialDirectory = folder.Text;
        if (picker.ShowDialog(this) == true) folder.Text = picker.FolderName;
    }

    private void SaveChanges()
    {
        try
        {
            try
            {
                draft.CaptureKey = Hotkeys.Normalize(capture.Text);
                draft.OcrKey = Hotkeys.Normalize(ocr.Text);
            }
            catch (Exception) { throw new ArgumentException("快捷键无效，请输入组合键或 F1 到 F24。"); }
            if (draft.CaptureKey == draft.OcrKey) throw new ArgumentException("两个快捷键不能相同。");
            var path = folder.Text.Trim();
            if (!Path.IsPathFullyQualified(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
                path.Contains('*') || path.Contains('?') || path.IndexOf(':', 2) >= 0 || File.Exists(path))
                throw new ArgumentException("请输入有效的保存目录完整路径。");
            draft.Folder = Path.GetFullPath(path);
            draft.Pattern = pattern.Text.Trim();
            _ = draft.FileStem(DateTime.Now);
            // The non-modal settings window can stay open through a capture session.
            draft.Ink = initial.Ink;
            draft.PenWidth = initial.PenWidth;
            save(draft, autoStart.IsChecked == true);
        }
        catch (Exception ex)
        {
            error.Text = ex.Message;
            error.ToolTip = ex.Message;
            return;
        }
        Close();
    }

    private sealed record Entry(string Name, string Path);

    private void ConfigureHistory()
    {
        history.Background = Brushes.Transparent;
        history.BorderThickness = new Thickness(0);
        history.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ScrollViewer.SetHorizontalScrollBarVisibility(history, ScrollBarVisibility.Disabled);
        history.ItemContainerStyle = (Style)XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ListBoxItem">
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="ListBoxItem">
                    <Border Name="Row" Background="#0DFFFFFF" Padding="14,10" Margin="0,0,4,6" CornerRadius="12">
                      <StackPanel>
                        <TextBlock Foreground="White" FontSize="15" Text="{Binding Name}" TextTrimming="CharacterEllipsis"/>
                        <TextBlock Foreground="#C6D2E1" FontSize="12" Margin="0,4,0,0" Text="{Binding Path}" ToolTip="{Binding Path}" TextTrimming="CharacterEllipsis"/>
                      </StackPanel>
                    </Border>
                    <ControlTemplate.Triggers>
                      <Trigger Property="IsMouseOver" Value="True">
                        <Setter TargetName="Row" Property="Background" Value="#20FFFFFF"/>
                      </Trigger>
                      <Trigger Property="IsSelected" Value="True">
                        <Setter TargetName="Row" Property="Background" Value="#604896FA"/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Style>
            """);
        history.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(history, d) != null)
                OpenSelected(false);
        };
    }

    private void OpenSelected(bool reveal)
    {
        if (history.SelectedItem is not Entry entry) return;
        try
        {
            var file = entry.Path;
            if (!Path.IsPathFullyQualified(file) || !File.Exists(file))
                throw new FileNotFoundException("找不到图片，文件可能已移动或删除。");
            if (Path.GetExtension(file).ToLowerInvariant() is not (".png" or ".jpg" or ".webp"))
                throw new InvalidOperationException("仅能打开保存的 PNG、JPG 和 WebP 图片。");
            if (reveal)
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\""));
            else
                Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            error.Text = "";
        }
        catch (Exception ex) { error.Text = ex.Message; error.ToolTip = ex.Message; }
    }

    public void Switch(bool showHistory)
    {
        viewingHistory = showHistory;
        Title = showHistory ? "Win SnipMark · 已保存截图" : "Win SnipMark · 设置";
        MarkSelected(optionsTab, !showHistory);
        MarkSelected(historyTab, showHistory);
        error.Text = "";
        if (showHistory && draft.History.Count == 0)
        {
            var empty = Glass.Label("还没有已保存的截图", 16, Glass.Hint);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            page.Content = empty;
            footer.Content = null;
        }
        else
        {
            if (showHistory)
            {
                history.ItemsSource = draft.History.Select(f => new Entry(Path.GetFileName(f), f)).ToList();
                history.SelectedIndex = 0;
            }
            page.Content = showHistory ? history : options;
            footer.Content = showHistory ? historyActions : optionsActions;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (e.Key == Key.Enter && viewingHistory && history.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            OpenSelected(false);
        }
        else base.OnPreviewKeyDown(e);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        nint window, int attribute, ref int value, int size);
}
