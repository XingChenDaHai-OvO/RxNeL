using System;
using System.Diagnostics;
using System.IO;

namespace RxNeL;

/// <summary>直接用客户端启动某个 place：RobloxPlayerBeta.exe "roblox://experiences/start?placeId=X"。</summary>
public static class GameLauncher
{
    public static string DeepLink(long placeId) => $"roblox://experiences/start?placeId={placeId}";

    public static bool TryLaunch(long placeId, out string message)
    {
        var version = Runtime.InstalledVersion ?? Deployment.GetNewestInstalledVersion();

        if (version is null)
        {
            message = "还没安装客户端";
            return false;
        }

        var exe = Path.Combine(Paths.VersionDir(version), "RobloxPlayerBeta.exe");

        if (!File.Exists(exe))
        {
            message = "客户端可执行文件缺失";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = $"\"{DeepLink(placeId)}\"",
                WorkingDirectory = Paths.VersionDir(version),
                UseShellExecute = true
            });

            message = "正在启动…";
            Logger.Info($"deep link 启动：{DeepLink(placeId)} ({exe})");
            return true;
        }
        catch (Exception ex)
        {
            message = $"启动失败：{ex.Message}";
            Logger.Warn(message);
            return false;
        }
    }
}
