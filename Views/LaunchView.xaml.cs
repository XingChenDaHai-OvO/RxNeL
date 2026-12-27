using System;
using System.Windows.Controls;

namespace RxNeL.Views;

/// <summary>概览页：只显示当前客户端状态，启动按钮固定在顶部。</summary>
public partial class LaunchView : UserControl
{
    public LaunchView()
    {
        InitializeComponent();

        Loaded += (_, _) => RefreshState();
        RefreshState();
    }

    public void RefreshState()
    {
        Runtime.InstalledVersion ??= Deployment.GetNewestInstalledVersion();

        var installed = Runtime.InstalledVersion;

        ClientStatusText.Text = installed is null
            ? "尚未安装客户端，点击顶部「启动 Roblox」会自动下载并启动"
            : Deployment.IsComplete(installed)
                ? $"当前客户端 {installed} 已就绪"
                : $"客户端 {installed} 不完整，启动时会自动修复";
    }
}
