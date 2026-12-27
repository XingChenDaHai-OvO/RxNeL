using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RxNeL;

public enum SavePromptChoice
{
    Cancel,
    Save,
    Discard
}

/// <summary>主题化的应用内对话框，替代系统 MessageBox（后者是 Windows 原生灰色弹框，和 UI 不搭）。</summary>
public partial class DialogWindow : Window
{
    public SavePromptChoice PromptResult { get; private set; } = SavePromptChoice.Cancel;

    public DialogWindow()
    {
        InitializeComponent();

        if (!Array.Exists(Environment.GetCommandLineArgs(),
                a => a.Equals("--uitest", StringComparison.OrdinalIgnoreCase) ||
                     a.Equals("--perftest", StringComparison.OrdinalIgnoreCase)))
        {
            RootBorder.Opacity = 0;
            var scale = new ScaleTransform(0.96, 0.96);
            RootBorder.RenderTransform = scale;
            var duration = TimeSpan.FromMilliseconds(160);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            Loaded += (_, _) =>
            {
                RootBorder.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
                scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                    new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
            };
        }
    }

    public void Setup(string title, string message, bool confirm, bool error)
    {
        TitleText.Text = title;
        MessageText.Text = message;

        CancelButton.Visibility = confirm ? Visibility.Visible : Visibility.Collapsed;
        OkButton.Content = confirm ? "确定" : "知道了";

        if (error)
        {
            TitleText.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
            OkButton.Style = (Style)FindResource("GhostButton");
        }

        Loaded += (_, _) => OkButton.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        PromptResult = SavePromptChoice.Save;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        PromptResult = SavePromptChoice.Cancel;
        DialogResult = false;
        Close();
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        PromptResult = SavePromptChoice.Discard;
        DialogResult = false;
        Close();
    }

    public void SetupUnsaved()
    {
        TitleText.Text = "设置尚未保存";
        MessageText.Text = "设置页有未保存的更改，离开前要保存吗？";

        DiscardButton.Visibility = Visibility.Visible;
        CancelButton.Content = "取消";
        OkButton.Content = "保存并离开";

        Loaded += (_, _) => OkButton.Focus();
    }
}

public static class AppDialog
{
    public static void Info(Window? owner, string title, string message) =>
        Show(owner, title, message, confirm: false, error: false);

    public static void Error(Window? owner, string title, string message) =>
        Show(owner, title, message, confirm: false, error: true);

    public static bool Confirm(Window? owner, string title, string message) =>
        Show(owner, title, message, confirm: true, error: false);

    public static SavePromptChoice AskSaveOrDiscard(Window? owner)
    {
        var dialog = new DialogWindow();

        if (owner is not null && owner.IsVisible)
            dialog.Owner = owner;
        else
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        dialog.SetupUnsaved();
        dialog.ShowDialog();

        return dialog.PromptResult;
    }

    private static bool Show(Window? owner, string title, string message, bool confirm, bool error)
    {
        var dialog = new DialogWindow();

        if (owner is not null && owner.IsVisible)
            dialog.Owner = owner;
        else
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        dialog.Setup(title, message, confirm, error);

        return dialog.ShowDialog() == true;
    }
}
