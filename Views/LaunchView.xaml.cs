using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RxNeL.Accounts;

namespace RxNeL.Views;

/// <summary>概览页：启动与多开固定在页面左下角，页面其余区域留给自定义背景。</summary>
public partial class LaunchView : UserControl
{
    public LaunchView()
    {
        InitializeComponent();

        MultiInstanceCheck.IsChecked = AppSettings.Current.MultiInstance;
        MultiInstanceCheck.Checked += (_, _) => SaveMultiInstance(true);
        MultiInstanceCheck.Unchecked += (_, _) => SaveMultiInstance(false);

        Loaded += OnLoaded;
        Unloaded += (_, _) => AccountVault.PrimaryChanged -= OnPrimaryChanged;
    }

    private long _avatarUserId;

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        AccountVault.PrimaryChanged -= OnPrimaryChanged;
        AccountVault.PrimaryChanged += OnPrimaryChanged;

        RefreshAccountCard();
        AnimateDockIn();
        AnimateAccountDockIn();
    }

    private void OnPrimaryChanged() =>
        Dispatcher.BeginInvoke(new Action(RefreshAccountCard));

    private void SaveMultiInstance(bool value)
    {
        if (AppSettings.Current.MultiInstance == value) return;

        AppSettings.Current.MultiInstance = value;
        AppSettings.Current.Save();

        Runtime.Status(value ? "多开已开启" : "多开已关闭");
    }

    private async void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;

        button.IsEnabled = false;

        try
        {
            await LaunchFlow.RunAsync(Window.GetWindow(this), LaunchHandler.CreateAppTarget(AppSettings.Current));
        }
        catch (Exception ex)
        {
            Runtime.Status($"启动失败：{ex.Message}");
            AppDialog.Error(Window.GetWindow(this), "启动失败", ex.Message);
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private void AccountDock_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (MainWindow.Instance is not { } window) return;

        window.SelectPage(2);

        if (window.PageView(2) is AccountsView accounts)
            Dispatcher.BeginInvoke(new Action(accounts.FocusPrimaryOrAdd), DispatcherPriority.Input);
    }

    private void AccountDock_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        AccountDock.SetResourceReference(Border.BackgroundProperty, "AccentSoftBrush");
        AccountDock.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
    }

    private void AccountDock_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        AccountDock.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        AccountDock.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
    }

    private void RefreshAccountCard()
    {
        AccountVault.Load();

        var primary = AccountVault.Primary;
        _avatarUserId = primary?.UserId ?? 0;

        AccountAvatarImage.BeginAnimation(Image.OpacityProperty, null);
        AccountAvatarImage.Source = null;
        AccountAvatarImage.Visibility = Visibility.Collapsed;
        AccountInitial.Visibility = Visibility.Visible;

        if (primary is null)
        {
            AccountCaption.Text = "主账号";
            AccountNameText.Text = "添加主账号";
            AccountStatusText.Text = "还没有账号记录，点击注册或添加";
            AccountInitial.Text = "+";
            return;
        }

        var display = string.IsNullOrWhiteSpace(primary.DisplayName) ? primary.Username : primary.DisplayName!;

        AccountCaption.Text = "主账号";
        AccountNameText.Text = display;
        AccountStatusText.Text = primary.UserId > 0
            ? $"@{primary.Username} · ID {primary.UserId}"
            : $"@{primary.Username} · {primary.Status}";
        AccountInitial.Text = string.IsNullOrWhiteSpace(display) ? "?" : display[..1].ToUpperInvariant();

        _ = LoadAvatarAsync(primary);
    }

    private async System.Threading.Tasks.Task LoadAvatarAsync(AccountRecord record)
    {
        if (record.UserId <= 0) return;

        var userId = record.UserId;

        try
        {
            var bytes = await AvatarClient.GetAvatarBytesAsync(userId, 140);

            if (bytes is null || userId != _avatarUserId) return;

            var bitmap = new BitmapImage();

            using (var stream = new System.IO.MemoryStream(bytes))
            {
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
            }

            AccountAvatarImage.Source = bitmap;
            AccountAvatarImage.Visibility = Visibility.Visible;
            AccountInitial.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            Logger.Warn($"首页主账号头像加载失败：{ex.Message}");
        }
    }

    private void AnimateDockIn()
    {
        if (IsAutomationRun) return;

        var duration = TimeSpan.FromMilliseconds(280);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        LaunchDock.BeginAnimation(OpacityProperty, null);
        LaunchDock.Opacity = 0;

        var scale = new ScaleTransform(0.97, 0.97);
        var translate = new TranslateTransform(-18, 10);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);

        LaunchDock.RenderTransformOrigin = new Point(0, 1);
        LaunchDock.RenderTransform = group;

        LaunchDock.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.97, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.97, 1, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-18, 0, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, duration) { EasingFunction = ease });
    }

    private void AnimateAccountDockIn()
    {
        if (IsAutomationRun) return;

        var duration = TimeSpan.FromMilliseconds(300);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        AccountDock.BeginAnimation(OpacityProperty, null);
        AccountDock.Opacity = 0;

        var scale = new ScaleTransform(0.97, 0.97);
        var translate = new TranslateTransform(18, 10);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);

        AccountDock.RenderTransformOrigin = new Point(1, 1);
        AccountDock.RenderTransform = group;

        AccountDock.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.97, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.97, 1, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(18, 0, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, duration) { EasingFunction = ease });
    }

    private static bool IsAutomationRun => Array.Exists(Environment.GetCommandLineArgs(),
        a => a.Equals("--uitest", StringComparison.OrdinalIgnoreCase) ||
             a.Equals("--perftest", StringComparison.OrdinalIgnoreCase));
}
