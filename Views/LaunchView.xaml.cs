using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RxNeL.Views;

/// <summary>概览页：完整展示最近玩过的游戏，启动按钮固定在窗口左下角。</summary>
public partial class LaunchView : UserControl
{
    public LaunchView()
    {
        InitializeComponent();

        RenderRecent(RecentGames.Latest.Count > 0
            ? RecentGames.Latest.ToList()
            : RecentGames.Load());

        Loaded += (_, _) =>
        {
            RecentGames.Updated -= OnRecentUpdated;
            RecentGames.Updated += OnRecentUpdated;
            RecentGames.StartAutoRefresh();
            RenderRecent(RecentGames.Latest.Count > 0
                ? RecentGames.Latest.ToList()
                : RecentGames.Load());
            _ = LoadRecentAsync();
        };

        Unloaded += (_, _) => RecentGames.Updated -= OnRecentUpdated;
    }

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
            List<RecentGame> games;

            if (force)
                games = await RecentGames.RefreshAsync();
            else if (RecentGames.Latest.Count > 0)
                games = RecentGames.Latest.ToList();
            else
                games = RecentGames.Load();

            if (games.Count == 0)
                games = await RecentGames.RefreshAsync();

            RenderRecent(games);
        }
        catch (Exception ex)
        {
            Logger.Warn($"最近游戏加载失败：{ex.Message}");
        }
    }

    private void OnRecentUpdated(List<RecentGame> games)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => RenderRecent(games)));
            return;
        }

        RenderRecent(games);
    }

    private void RenderRecent(List<RecentGame> games)
    {
        RecentList.Children.Clear();

        if (!AppSettings.Current.ShowRecentOnHome)
        {
            RecentEmptyText.Text = "最近玩过已隐藏，可在 设置 → 外观 开启";
            RecentEmptyText.Visibility = Visibility.Visible;
            return;
        }

        if (games.Count == 0)
        {
            RecentEmptyText.Text = "还没有记录，进过一次游戏后会显示在这里";
            RecentEmptyText.Visibility = Visibility.Visible;
            return;
        }

        RecentEmptyText.Visibility = Visibility.Collapsed;
        RecentHint.Text = "左键直接启动，右键打开网页";

        foreach (var game in games.Take(24))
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
            Cursor = System.Windows.Input.Cursors.Hand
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
                bitmap.UriSource = new Uri(game.IconUrl);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 200;
                bitmap.EndInit();
                image.Source = bitmap;
            }
            catch
            {
                // 图标加载失败就留底色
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
        card.ToolTip = $"{game.DisplayName}\n{game.LastPlayedText}\n左键启动 / 右键打开网页";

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
        card.MouseLeftButtonUp += (_, _) =>
        {
            if (GameLauncher.TryLaunch(game.PlaceId, out var message))
                Runtime.Status($"{game.DisplayName} {message}");
            else
                OpenUrl(game.GameUrl);
        };
        card.MouseRightButtonUp += (_, _) => OpenUrl(game.GameUrl);

        return card;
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
