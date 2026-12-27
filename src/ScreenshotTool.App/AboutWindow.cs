using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace ScreenshotTool.App;

internal sealed class AboutWindow : Window
{
    internal static string ProductVersion { get; } = typeof(AboutWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    internal AboutWindow(string capture, string ocr)
    {
        Title = "关于 Win SnipMark";
        Width = 450;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Glass.ColorBrush("#161E2D");
        var panel = new StackPanel { Margin = new Thickness(26) };
        Content = panel;
        var mode = RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly ? "低资源模式" : "硬件加速优先";
        panel.Children.Add(Glass.Label("Win SnipMark", 25));
        panel.Children.Add(Glass.Label($"{ProductVersion}  ·  Windows {RuntimeInformation.ProcessArchitecture}", 14, Glass.Hint));
        var details = new StackPanel { Margin = new Thickness(0, 20, 0, 20) };
        foreach (var (name, value) in new[] { ("渲染方式", mode), ("截屏快捷键", capture), ("文字识别快捷键", ocr) })
        {
            var line = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var label = Glass.Label(name, 14, Glass.Hint);
            label.Width = 150;
            line.Children.Add(label);
            line.Children.Add(Glass.Label(value));
            details.Children.Add(line);
        }
        panel.Children.Add(details);
        void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法打开"); }
        }
        var row = Glass.Row();
        row.Children.Add(Glass.Button("项目主页", () => Open("https://github.com/partynever3nd/win-snipmark")));
        row.Children.Add(Glass.Button("第三方许可", () =>
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "Licenses");
            if (Directory.Exists(folder)) Open(folder);
            else MessageBox.Show(this, "请从完整便携包解压 Licenses 文件夹到程序所在目录。", Title);
        }));
        row.Children.Add(Glass.Button("完成", Close, width: 94, primary: true));
        panel.Children.Add(row);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}
