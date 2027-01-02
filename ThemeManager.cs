using System;
using System.Collections.Generic;
using System.Windows;
using Microsoft.Win32;

namespace RxNeL;

public enum ThemeMode
{
    System,
    Light,
    Dark,
    Ocean,
    Sakura,
    Purple,
    Amber,
    Ice
}

public sealed record ThemeInfo(ThemeMode Mode, string Setting, string DisplayName, bool IsDark);

/// <summary>WPF 版主题切换：整体替换第一套合并字典（颜色），样式引用 DynamicResource 自动跟随。</summary>
public static class ThemeManager
{
    public static readonly IReadOnlyList<ThemeInfo> ThemeList = new[]
    {
        new ThemeInfo(ThemeMode.System, "system", "跟随系统", false),
        new ThemeInfo(ThemeMode.Light, "light", "浅色", false),
        new ThemeInfo(ThemeMode.Dark, "dark", "深色", true),
        new ThemeInfo(ThemeMode.Ocean, "ocean", "深海", true),
        new ThemeInfo(ThemeMode.Sakura, "sakura", "樱花", false),
        new ThemeInfo(ThemeMode.Purple, "purple", "紫夜", true),
        new ThemeInfo(ThemeMode.Amber, "amber", "琥珀", true),
        new ThemeInfo(ThemeMode.Ice, "ice", "冰蓝", false)
    };

    public static ThemeMode Mode { get; private set; } = ThemeMode.System;
    public static bool IsDark { get; private set; }

    public static ThemeInfo CurrentInfo => Find(Mode);

    public static ThemeInfo Find(ThemeMode mode)
    {
        foreach (var theme in ThemeList)
            if (theme.Mode == mode) return theme;

        return ThemeList[0];
    }

    public static int IndexOf(ThemeMode mode)
    {
        for (var i = 0; i < ThemeList.Count; i++)
            if (ThemeList[i].Mode == mode) return i;

        return 0;
    }

    public static event Action? Changed;

    public static ThemeMode ParseMode(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "dark" => ThemeMode.Dark,
        "light" => ThemeMode.Light,
        "ocean" => ThemeMode.Ocean,
        "sakura" => ThemeMode.Sakura,
        "purple" => ThemeMode.Purple,
        "amber" => ThemeMode.Amber,
        "ice" => ThemeMode.Ice,
        _ => ThemeMode.System
    };

    public static string ModeToSetting(ThemeMode mode) => Find(mode).Setting;

    public static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");

            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void Initialize(ThemeMode mode) => SetMode(mode);

    public static void SetMode(ThemeMode mode)
    {
        Mode = mode;

        var resolved = mode == ThemeMode.System
            ? (SystemPrefersDark() ? ThemeMode.Dark : ThemeMode.Light)
            : mode;

        IsDark = resolved is ThemeMode.Dark or ThemeMode.Ocean or ThemeMode.Purple or ThemeMode.Amber;

        var file = resolved switch
        {
            ThemeMode.Light => "Light",
            ThemeMode.Dark => "Dark",
            ThemeMode.Ocean => "Ocean",
            ThemeMode.Sakura => "Sakura",
            ThemeMode.Purple => "Purple",
            ThemeMode.Amber => "Amber",
            ThemeMode.Ice => "Ice",
            _ => "Light"
        };

        var app = Application.Current;
        if (app is not null)
        {
            var dictionary = new ResourceDictionary
            {
                Source = new Uri($"Themes/{file}.xaml", UriKind.Relative)
            };

            var merged = app.Resources.MergedDictionaries;

            if (merged.Count > 0)
                merged[0] = dictionary;
            else
                merged.Add(dictionary);
        }

        Changed?.Invoke();
    }
}
