using System;
using System.Runtime.InteropServices;

namespace RxNeL;

/// <summary>
/// 窗口四角圆角：Windows 11 用 DWM 原生圆角，Windows 10 用圆角窗口区域兜底。
/// </summary>
internal static class WindowCorners
{
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const int DwmwcpDoNotRound = 1;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    public static void Apply(IntPtr hwnd, int width, int height, bool maximized)
    {
        if (hwnd == IntPtr.Zero) return;

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            var preference = maximized ? DwmwcpDoNotRound : DwmwcpRound;

            try
            {
                if (DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref preference, sizeof(int)) == 0)
                    return;
            }
            catch
            {
                // 旧版本 Windows 11 可能不支持该属性，继续走区域兜底
            }
        }

        if (maximized)
        {
            SetWindowRgn(hwnd, IntPtr.Zero, true);
            return;
        }

        if (width <= 0 || height <= 0) return;

        var radius = 12;

        try
        {
            var dpi = GetDpiForWindow(hwnd);
            if (dpi > 0) radius = (int)Math.Round(12.0 * dpi / 96.0);
        }
        catch
        {
            // 保持默认 12px
        }

        var region = CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);

        if (region == IntPtr.Zero) return;

        if (SetWindowRgn(hwnd, region, true) == 0)
            DeleteObject(region);
    }
}
