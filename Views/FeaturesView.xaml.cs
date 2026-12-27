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
        Render(RecentGames.Latest.Count > 0 ? RecentGames.Latest.ToList() : RecentGames.Load());

        Loaded += (_, _) =>
        {
            ShowStoreUrl();
            RecentGames.Updated -= OnRecentUpdated;
            RecentGames.Updated += OnRecentUpdated;
            RecentGames.StartAutoRefresh();
            Render(RecentGames.Latest.Count > 0 ? RecentGames.Latest.ToList() : RecentGames.Load());
            _ = LoadRecentAsync();
        };

        Unloaded += (_, _) => RecentGames.Updated -= OnRecentUpdated;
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

    // ─────────────────────────── 快捷启动 ───────────────────────────

    private void QuickLaunch_Click(object sender, RoutedEventArgs e) => TryQuickLaunch();

    private void QuickBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;

        e.Handled = true;
        TryQuickLaunch();
    }

    private void TryQuickLaunch()
    {
        var input = QuickBox.Text.Trim();

        if (input.Length == 0)
        {
            QuickStatus.Text = "先输入 Place ID 或游戏链接";
            return;
        }

        if (!GameLauncher.TryParsePlaceId(input, out var placeId))
        {
            QuickStatus.Text = "没认出游戏 ID，检查一下输入";
            return;
        }

        if (GameLauncher.TryLaunch(placeId, out var message))
        {
            QuickStatus.Text = $"正在启动 Place {placeId}";
            Runtime.Status($"快捷启动 Place {placeId} {message}");
        }
        else
        {
            QuickStatus.Text = message;
            Runtime.Status(message);
        }
    }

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
            List<RecentGame> games;

            if (force)
                games = await RecentGames.RefreshAsync();
            else if (RecentGames.Latest.Count > 0)
                games = RecentGames.Latest.ToList();
            else
                games = RecentGames.Load();

            if (games.Count == 0)
                games = await RecentGames.RefreshAsync();

            Render(games);
        }
        catch (Exception ex)
        {
            RecentHint.Text = $"加载失败：{ex.Message}";
        }
    }

    private void OnRecentUpdated(List<RecentGame> games)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => Render(games)));
            return;
        }

        Render(games);
    }

    private void Render(List<RecentGame> games)
    {
        RecentList.Children.Clear();

        if (games.Count == 0)
        {
            RecentHint.Text = "还没记录：进过一次游戏后再回来看看";
            return;
        }

        RecentHint.Text = "左键启动，右键打开网页";

        foreach (var game in games)
            RecentList.Children.Add(BuildTile(game));
    }

    private UIElement BuildTile(RecentGame game)
    {
        var card = new Border
        {
            Width = 124,
            Margin = new Thickness(3, 3, 9, 8),
            Padding = new Thickness(9, 9, 9, 10),
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand
        };
        card.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

        var panel = new StackPanel();

        var icon = new Border
        {
            Width = 104,
            Height = 104,
            CornerRadius = new CornerRadius(12),
            HorizontalAlignment = HorizontalAlignment.Center,
            ClipToBounds = true
        };
        icon.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");

        var image = new Image { Stretch = Stretch.UniformToFill };

        if (!string.IsNullOrEmpty(game.IconUrl))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(game.IconUrl, UriKind.RelativeOrAbsolute);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 200;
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
            Text = game.DisplayName,
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            Margin = new Thickness(0, 8, 0, 0),
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 104
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

        var time = new TextBlock
        {
            Text = game.LastPlayedText,
            FontSize = 9.5,
            Margin = new Thickness(0, 3, 0, 0),
            TextAlignment = TextAlignment.Center
        };
        time.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        panel.Children.Add(icon);
        panel.Children.Add(name);
        panel.Children.Add(time);

        card.Child = panel;
        card.ToolTip = $"{game.DisplayName}\n{game.LastPlayedText}\n左键启动 / 右键打开游戏页";

        card.MouseEnter += (_, _) =>
        {
            card.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        };
        card.MouseLeave += (_, _) =>
        {
            card.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        };
        card.MouseLeftButtonUp += (_, _) => Launch(game);
        card.MouseRightButtonUp += (_, _) => OpenUrl(game.GameUrl);

        return card;
    }

    /// <summary>直接启动：找到已安装的客户端，用 roblox:// deep link 拉起。</summary>
    private void Launch(RecentGame game)
    {
        if (GameLauncher.TryLaunch(game.PlaceId, out var message))
        {
            Runtime.Status($"{game.DisplayName} {message}");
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
