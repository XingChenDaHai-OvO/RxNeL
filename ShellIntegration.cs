using System;
using System.IO;
using Microsoft.Win32;

namespace RxNeL;

/// <summary>开机自启和桌面快捷方式，只写当前用户，不需要管理员权限。</summary>
public static class ShellIntegration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "RxNeL";
    private const string ShortcutFileName = "RxNeL.lnk";

    public static string DesktopShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutFileName);

    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValueName) is string command && !string.IsNullOrWhiteSpace(command);
        }
        catch (Exception ex)
        {
            Logger.Warn($"读取开机自启状态失败：{ex.Message}");
            return false;
        }
    }

    public static bool SetStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);

            if (enabled)
            {
                var exe = Paths.ExecutablePath;
                key.SetValue(RunValueName, $"\"{exe}\" --startup", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception ex)
        {
            Logger.Error("设置开机自启失败", ex);
            return false;
        }
    }

    public static bool HasDesktopShortcut() => File.Exists(DesktopShortcutPath);

    public static bool SetDesktopShortcut(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                if (File.Exists(DesktopShortcutPath))
                    File.Delete(DesktopShortcutPath);

                return true;
            }

            var shellType = Type.GetTypeFromProgID("WScript.Shell");

            if (shellType is null) return false;

            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(DesktopShortcutPath);

            shortcut.TargetPath = Paths.ExecutablePath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(Paths.ExecutablePath) ?? string.Empty;
            shortcut.IconLocation = Paths.ExecutablePath + ",0";
            shortcut.Description = "Rx | NeL Roblox 启动器";
            shortcut.Save();

            return File.Exists(DesktopShortcutPath);
        }
        catch (Exception ex)
        {
            Logger.Error("设置桌面快捷方式失败", ex);
            return false;
        }
    }
}
