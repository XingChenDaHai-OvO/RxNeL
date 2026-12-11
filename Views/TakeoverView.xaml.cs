using System;
using System.Windows;
using System.Windows.Controls;

namespace RxNeL.Views;

/// <summary>设置 → 接管：接管 / 恢复 roblox-player 协议。</summary>
public partial class TakeoverView : UserControl
{
    public TakeoverView()
    {
        InitializeComponent();
        Refresh();
    }

    private void TakeOver_Click(object sender, RoutedEventArgs e)
    {
        ProtocolRegistrar.TakeOver(out var message);
        Refresh(message);
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        ProtocolRegistrar.Restore(out var message);
        Refresh(message);
    }

    private void Refresh(string? message = null)
    {
        var takenOver = ProtocolRegistrar.IsTakenOver();

        ProtocolStatus.Text = message ?? (takenOver
            ? "状态：已接管（浏览器点 Play 走本启动器）"
            : "状态：未接管（浏览器点 Play 由系统默认程序处理）");

        var command = ProtocolRegistrar.GetCommand(ProtocolRegistrar.PlayerProtocol);
        CommandText.Text = string.IsNullOrWhiteSpace(command) ? "" : $"当前命令：{command}";

        Logger.Info($"[接管] {ProtocolStatus.Text}");
    }
}
