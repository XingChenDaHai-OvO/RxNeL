using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace RxNeL;

/// <summary>直接用客户端启动某个 place：RobloxPlayerBeta.exe "roblox://experiences/start?placeId=X"。</summary>
public static class GameLauncher
{
    public static string DeepLink(long placeId) => $"roblox://experiences/start?placeId={placeId}";

    /// <summary>接受数字 placeId、游戏页面链接或 roblox:// 深度链接。</summary>
    public static bool TryParsePlaceId(string? input, out long placeId)
    {
        placeId = 0;

        if (string.IsNullOrWhiteSpace(input)) return false;

        var text = input.Trim();

        if (long.TryParse(text, out var direct) && direct > 0)
        {
            placeId = direct;
            return true;
        }

        var match = Regex.Match(text,
            @"(?:/games/|/place/|placeId=|placeid=|/places/)(\d{1,20})",
            RegexOptions.IgnoreCase);

        return match.Success
               && long.TryParse(match.Groups[1].Value, out placeId)
               && placeId > 0;
    }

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
