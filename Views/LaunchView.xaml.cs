using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RxNeL.Views;

/// <summary>首页只保留两件事：多开开关 + 启动按钮（做大）。</summary>
public partial class LaunchView : UserControl
{
    public LaunchView()
    {
        InitializeComponent();

        MultiInstanceCheck.IsChecked = AppSettings.Current.MultiInstance;
        MultiInstanceCheck.Checked += (_, _) => SaveMultiInstance(true);
        MultiInstanceCheck.Unchecked += (_, _) => SaveMultiInstance(false);

        Runtime.StatusChanged += OnStatus;

        HomeActions.Visibility = AppSettings.Current.ShowRecentOnHome ? Visibility.Visible : Visibility.Collapsed;

        Loaded += (_, _) =>
        {
            RefreshState();
            _ = LoadRecentAsync();
        };
        Unloaded += (_, _) => Runtime.StatusChanged -= OnStatus;
    }

    private void OnStatus(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => OnStatus(text));
            return;
        }

        StatusText.Text = text;
    }

    private void SaveMultiInstance(bool value)
    {
        if (AppSettings.Current.MultiInstance == value) return;

        AppSettings.Current.MultiInstance = value;
        AppSettings.Current.Save();

        Runtime.Status(value ? "多开已开启" : "多开已关闭");
    }

    public void RefreshState()
    {
        Runtime.InstalledVersion ??= Deployment.GetNewestInstalledVersion();

        var installed = Runtime.InstalledVersion;

        StatusText.Text = installed is null
            ? "尚未安装客户端 —— 点下面按钮会自动下载并启动"
            : Deployment.IsComplete(installed)
                ? $"客户端 {installed} 就绪"
                : $"客户端 {installed} 不完整，启动时会自动修复";
    }

    private async void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var owner = Window.GetWindow(this);

        button.IsEnabled = false;

        try
        {
            await LaunchFlow.RunAsync(owner, LaunchHandler.CreateAppTarget(AppSettings.Current));
        }
        finally
        {
            button.IsEnabled = true;
            RefreshState();
        }
    }
    // ─────────────────────────── 最近玩过 / 充值 ───────────────────────────

    private async void RecentRefresh_Click(object sender, RoutedEventArgs e)
    {
        RecentRefreshButton.IsEnabled = false;

        try
        {
            await LoadRecentAsync(force: true);
        }
        finally
        {
            RecentRefreshButton.IsEnabled = true;
        }
    }

    private async System.Threading.Tasks.Task LoadRecentAsync(bool force = false)
    {
        try
        {
            var games = force ? await RecentGames.RefreshAsync() : RecentGames.Load();

            if (games.Count == 0)
                games = await RecentGames.RefreshAsync();

            RenderRecent(games);
        }
        catch (Exception ex)
        {
            Logger.Warn($"最近游戏加载失败：{ex.Message}");
        }
    }

    private void RenderRecent(System.Collections.Generic.List<RecentGame> games)
    {
        RecentList.Children.Clear();

        var showRecent = AppSettings.Current.ShowRecentOnHome && games.Count > 0;

        RecentPanel.Visibility = showRecent ? Visibility.Visible : Visibility.Collapsed;
        HomeActions.Visibility = showRecent ? Visibility.Visible : Visibility.Collapsed;

        if (!showRecent) return;

        HomeActions.Visibility = AppSettings.Current.ShowRecentOnHome ? Visibility.Visible : Visibility.Collapsed;

        foreach (var game in games.Take(14))
            RecentList.Children.Add(BuildTile(game));
    }

    private UIElement BuildTile(RecentGame game)
    {
        var panel = new StackPanel { Width = 92, Margin = new Thickness(2, 0, 10, 10) };

        var icon = new Border
        {
            Width = 72,
            Height = 72,
            CornerRadius = new CornerRadius(14),
            Background = (Brush)FindResource("SurfaceAltBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            ClipToBounds = true
        };

        var image = new Image { Stretch = Stretch.UniformToFill };

        if (!string.IsNullOrEmpty(game.IconUrl))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(game.IconUrl);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 150;
                bitmap.EndInit();
                image.Source = bitmap;
            }
            catch
            {
                // 图标加载失败就留空底色
            }
        }

        icon.Child = image;

        var name = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(game.Name) ? $"Place {game.PlaceId}" : game.Name,
            FontSize = 10,
            Margin = new Thickness(0, 6, 0, 0),
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 92,
            Foreground = (Brush)FindResource("TextBrush")
        };

        var time = new TextBlock
        {
            Text = game.LastPlayedText,
            FontSize = 9,
            TextAlignment = TextAlignment.Center,
            Foreground = (Brush)FindResource("MutedBrush")
        };

        panel.Children.Add(icon);
        panel.Children.Add(name);
        panel.Children.Add(time);

        panel.ToolTip = $"{game.Name}\n{game.LastPlayedText}\n点击打开 Roblox 页面";
        panel.Cursor = System.Windows.Input.Cursors.Hand;
        panel.MouseLeftButtonUp += (_, _) =>
        {
            if (GameLauncher.TryLaunch(game.PlaceId, out var message))
                Runtime.Status($"{game.Name} {message}");
            else
                OpenUrl(game.GameUrl);
        };

        return panel;
    }

    private static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Logger.Warn($"打开链接失败：{ex.Message}");
        }
    }
}
