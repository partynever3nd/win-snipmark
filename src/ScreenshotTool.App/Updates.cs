using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ScreenshotTool.Core;
using Forms = System.Windows.Forms;

namespace ScreenshotTool.App;

internal sealed partial class TrayHost
{
    private readonly Forms.ToolStripMenuItem updateItem;
    private readonly DispatcherTimer updateTimer = new(DispatcherPriority.ApplicationIdle)
    {
        Interval = TimeSpan.FromMinutes(1)
    };
    private CancellationTokenSource? pendingCheck;
    private UpdateWindow? updateWindow;
    private ReleaseResult? available;
    private bool updateBalloon;

    private void CheckWhenIdle(object? sender, EventArgs args)
    {
        if (busy || pendingCheck != null || !prefs.CheckForUpdates ||
            !ReleaseChecker.Due(prefs.LastUpdateCheckUtc, DateTimeOffset.UtcNow)) return;
        _ = CheckAsync();
    }

    private void ShowUpdates()
    {
        if (busy) return;
        if (updateWindow != null) { updateWindow.Activate(); return; }
        updateWindow = new UpdateWindow(() => _ = CheckAsync());
        updateWindow.Closed += (_, _) => updateWindow = null;
        updateWindow.Show();
        if (available != null) updateWindow.Display(available);
        else if (pendingCheck == null) _ = CheckAsync();
    }

    private async Task CheckAsync()
    {
        if (pendingCheck != null) return;
        using var request = new CancellationTokenSource();
        pendingCheck = request;
        updateWindow?.Display(null);
        try
        {
            // Keep proxy discovery, HTTP and response parsing off the capture dispatcher.
            var result = await Task.Run(() => ReleaseChecker.CheckAsync(AboutWindow.ProductVersion, request.Token));
            if (request.IsCancellationRequested) return;
            if (prefs.CheckForUpdates)
            {
                prefs.LastUpdateCheckUtc = DateTimeOffset.UtcNow;
                try { store.Write(prefs); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            bool notify = result.Status == ReleaseStatus.Available && available != result;
            if (result.Status is ReleaseStatus.Current or ReleaseStatus.Empty) available = null;
            if (result.Status == ReleaseStatus.Available) available = result;
            updateItem.Text = available == null ? "检查更新" : $"发现新版 {available.Tag}…";
            if (updateWindow != null) updateWindow.Display(result);
            else if (notify && prefs.CheckForUpdates && !busy)
            {
                updateBalloon = true;
                tray.ShowBalloonTip(5000, "Win SnipMark", $"发现新版 {result.Tag}，点击查看详情。", Forms.ToolTipIcon.Info);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Debug.WriteLine($"Update check failed: {ex.GetType().Name}");
            if (!request.IsCancellationRequested) updateWindow?.Display(new(ReleaseStatus.Unavailable));
        }
        finally
        {
            pendingCheck = null;
            // A manual check can be opened while an opted-out background request is cancelling.
            if (request.IsCancellationRequested && updateWindow != null &&
                !updateWindow.Dispatcher.HasShutdownStarted) _ = CheckAsync();
        }
    }
}

internal sealed class UpdateWindow : Window
{
    private readonly TextBlock status = Glass.Label("", 17);
    private readonly TextBlock detail = Glass.Label("", 13, Glass.Hint);
    private readonly Button retry, download;
    private string? tag;

    internal UpdateWindow(Action check)
    {
        Title = "Win SnipMark · 检查更新";
        Width = 455;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Glass.ColorBrush("#161E2D");
        var panel = new StackPanel { Margin = new Thickness(26) };
        Content = panel;
        panel.Children.Add(Glass.Label("版本更新", 24));
        panel.Children.Add(Glass.Label($"Win SnipMark  ·  当前版本 {AboutWindow.ProductVersion}", 14, Glass.Hint));
        status.Margin = new Thickness(0, 24, 0, 6);
        status.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(status);
        detail.TextWrapping = TextWrapping.Wrap;
        detail.Margin = new Thickness(0, 0, 0, 20);
        panel.Children.Add(detail);
        var actions = Glass.Row();
        download = Glass.Button("查看发布页", OpenRelease, width: 124, primary: true);
        retry = Glass.Button("重新检查", check, width: 108);
        actions.Children.Add(download);
        actions.Children.Add(retry);
        actions.Children.Add(Glass.Button("关闭", Close, width: 80));
        panel.Children.Add(actions);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Display(null);
    }

    internal void Display(ReleaseResult? result)
    {
        tag = result?.Status == ReleaseStatus.Available ? result.Tag : null;
        download.Visibility = result?.Status is ReleaseStatus.Available or ReleaseStatus.RateLimited or ReleaseStatus.Unavailable
            or ReleaseStatus.Timeout ? Visibility.Visible : Visibility.Collapsed;
        retry.IsEnabled = result != null;
        (status.Text, detail.Text) = result?.Status switch
        {
            null => ("正在检查更新…", "正在查询 GitHub 公开版本信息。可以关闭窗口继续截屏。"),
            ReleaseStatus.Available => ($"发现新版 {tag}", "在 GitHub 查看更新说明，按需选择安装包或便携包。"),
            ReleaseStatus.Current => ("没有可用更新", "暂未找到适用于当前版本的更新。"),
            ReleaseStatus.Empty => ("暂未发布版本", "项目还没有公开的 GitHub Release。"),
            ReleaseStatus.Timeout => ("检查超时", "请稍后重试。截屏和文字识别仍可使用。"),
            ReleaseStatus.RateLimited => ("GitHub 暂时限制了检查次数", "请稍后重试，或直接在浏览器中查看发布页。"),
            _ => ("暂时无法检查更新", "请检查网络连接或稍后重试。截屏和文字识别仍可使用。")
        };
    }

    private void OpenRelease()
    {
        var url = "https://github.com/partynever3nd/win-snipmark/releases";
        if (tag != null) url += "/tag/" + Uri.EscapeDataString(tag);
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception) { detail.Text = "无法打开浏览器，请从「关于」进入项目主页查看发行版。"; }
    }
}
