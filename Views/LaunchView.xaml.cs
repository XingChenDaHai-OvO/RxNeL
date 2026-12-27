using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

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

        Loaded += (_, _) => AnimateDockIn();
    }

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

    private void AnimateDockIn()
    {
        if (Array.Exists(Environment.GetCommandLineArgs(),
                a => a.Equals("--uitest", StringComparison.OrdinalIgnoreCase) ||
                     a.Equals("--perftest", StringComparison.OrdinalIgnoreCase)))
            return;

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
}
