using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RxNeL.Views;

/// <summary>「功能」板块：Robux 充值、最近玩过（点一下直接启动）、常用入口。</summary>
public partial class FeaturesView : UserControl
{
    public FeaturesView()
    {
        InitializeComponent();

        ShowStoreUrl();
        _ = LoadRecentAsync();

        Loaded += (_, _) =>
        {
            ShowStoreUrl();
            _ = LoadRecentAsync();
        };
    }

    private void ShowStoreUrl()
    {
        StoreUrlText.Text = string.IsNullOrWhiteSpace(AppSettings.Current.RobuxStoreUrl)
            ? "https://m.3fplayer.cn/game/roblox"
            : AppSettings.Current.RobuxStoreUrl.Trim();
    }

    // ─────────────────────────── 充值 ───────────────────────────

    private void Store_Click(object sender, RoutedEventArgs e) => OpenUrl(StoreUrl());

    private void CopyStore_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(StoreUrl());
            Runtime.Status("充值链接已复制");
        }
        catch (Exception ex)
        {
            Runtime.Status($"复制失败：{ex.Message}");
        }
    }

    private static string StoreUrl() => string.IsNullOrWhiteSpace(AppSettings.Current.RobuxStoreUrl)
        ? "https://m.3fplayer.cn/game/roblox"
        : AppSettings.Current.RobuxStoreUrl.Trim();

    // ─────────────────────────── 最近玩过 ───────────────────────────

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        RecentHint.Text = "正在扫描日志…";
        await LoadRecentAsync(force: true);
    }

    private async System.Threading.Tasks.Task LoadRecentAsync(bool force = false)
    {
        try
        {
            var games = force ? await RecentGames.RefreshAsync() : RecentGames.Load();

            if (games.Count == 0)
                games = await RecentGames.RefreshAsync();

            Render(games);
        }
        catch (Exception ex)
        {
            RecentHint.Text = $"加载失败：{ex.Message}";
        }
    }

    private void Render(List<RecentGame> games)
    {
        RecentList.Children.Clear();

        if (games.Count == 0)
        {
            RecentHint.Text = "还没记录：进过一次游戏后再回来看看";
            return;
        }

        RecentHint.Text = "左键直接启动，右键打开游戏页";

        foreach (var game in games)
            RecentList.Children.Add(BuildTile(game));
    }

    private UIElement BuildTile(RecentGame game)
    {
        var panel = new StackPanel { Width = 96, Margin = new Thickness(2, 0, 12, 12), Cursor = Cursors.Hand };

        var icon = new Border
        {
            Width = 80,
            Height = 80,
            CornerRadius = new CornerRadius(16),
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
                bitmap.UriSource = new Uri(game.IconUrl, UriKind.RelativeOrAbsolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 160;
                bitmap.EndInit();
                image.Source = bitmap;
            }
            catch
            {
                // 图标缺失就留底色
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
            MaxWidth = 96,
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

        panel.ToolTip = $"{game.Name}\n{game.LastPlayedText}\n左键启动 / 右键打开游戏页";

        panel.MouseLeftButtonUp += (_, _) => Launch(game);
        panel.MouseRightButtonUp += (_, _) => OpenUrl(game.GameUrl);

        return panel;
    }

    /// <summary>直接启动：找到已安装的客户端，用 roblox:// deep link 拉起。</summary>
    private void Launch(RecentGame game)
    {
        if (GameLauncher.TryLaunch(game.PlaceId, out var message))
        {
            Runtime.Status($"{game.Name} {message}");
            return;
        }

        Runtime.Status($"{message}，已改为打开游戏页");
        OpenUrl(game.GameUrl);
    }

    // ─────────────────────────── 快捷入口 ───────────────────────────

    private void OpenSite_Click(object sender, RoutedEventArgs e) => OpenUrl("https://www.roblox.com/");

    private void OpenAccount_Click(object sender, RoutedEventArgs e) => OpenUrl("https://www.roblox.com/my/account");

    private void OpenTrade_Click(object sender, RoutedEventArgs e) => OpenUrl("https://www.roblox.com/transactions");

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Warn($"打开链接失败：{ex.Message}");
        }
    }
}
