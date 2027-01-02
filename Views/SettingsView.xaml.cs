using System;
using System.Windows;
using System.Windows.Controls;

namespace RxNeL.Views;

public partial class SettingsView : UserControl
{
    private bool _loading;
    private bool _dirty;
    private string _savedSnapshot = string.Empty;
    private string _savedCookie = string.Empty;

    public bool IsDirty => _dirty;

    public SettingsView()
    {
        InitializeComponent();

        foreach (var theme in ThemeManager.ThemeList)
            ThemeBox.Items.Add(theme.DisplayName);

        LoadFromSettings();
        AttachDirtyHandlers();

        ThemeManager.Changed += SyncThemeBox;
        Loaded += (_, _) =>
        {
            SyncThemeBox();
            UpdateSaveState();
            LauncherAuthService.Changed -= OnLauncherAuthChanged;
            LauncherAuthService.Changed += OnLauncherAuthChanged;
            UpdateLauncherAccountStatus();
        };
        Unloaded += (_, _) => LauncherAuthService.Changed -= OnLauncherAuthChanged;
    }

    private void LoadFromSettings()
    {
        var settings = AppSettings.Current;

        _loading = true;

        ThemeBox.SelectedIndex = ThemeManager.IndexOf(ThemeManager.Mode);

        FastFlagCheck.IsChecked = settings.EnableFastFlags;
        RpcCheck.IsChecked = settings.EnableDiscordRpc;
        ModsCheck.IsChecked = settings.EnableMods;
        AutoUpdateCheck.IsChecked = settings.AutoUpdate;
        MinimizeCheck.IsChecked = settings.MinimizeOnLaunch;
        AppUpdateCheck.IsChecked = settings.AutoCheckAppUpdate;
        FriendMonitorCheck.IsChecked = settings.EnableFriendMonitor;
        FriendCookieBox.Password = FriendMonitor.LoadCookie() ?? string.Empty;
        _savedCookie = FriendCookieBox.Password.Trim();
        StartWithWindowsCheck.IsChecked = ShellIntegration.IsStartupEnabled();
        DesktopShortcutCheck.IsChecked = ShellIntegration.HasDesktopShortcut();
        UpdateShellIntegrationStatus();

        LegacyArgsCheck.IsChecked = settings.UseLegacyArgs;
        CleanLaunchCheck.IsChecked = settings.CleanLaunch;
        HudCheck.IsChecked = settings.ShowHud;
        HotkeyCheck.IsChecked = settings.EnableHotkeys;
        ProxyBox.Text = settings.ProxyUrl;
        RobloxLocaleBox.Text = settings.RobloxLocale;
        GameLocaleBox.Text = settings.GameLocale;
        DiscordIdBox.Text = settings.DiscordClientId;
        TemplateBox.Text = settings.LaunchArgsTemplate;
        UpdateRepoBox.Text = settings.UpdateRepo;
        UpdateManifestBox.Text = settings.UpdateManifestUrl;

        UpdateStatusText.Text = $"当前版本：v{UpdateChecker.LocalVersion}";

        _loading = false;
        _savedSnapshot = CaptureSnapshot();
        SetDirtyState(false);
    }

    private void AttachDirtyHandlers()
    {
        foreach (var box in new[]
                 {
                     FastFlagCheck, RpcCheck, ModsCheck, AutoUpdateCheck, MinimizeCheck, AppUpdateCheck,
                     LegacyArgsCheck, CleanLaunchCheck, HudCheck, HotkeyCheck, FriendMonitorCheck
                 })
        {
            box.Checked += OnSettingChanged;
            box.Unchecked += OnSettingChanged;
        }

        foreach (var box in new[]
                 {
                     ProxyBox, RobloxLocaleBox, GameLocaleBox, DiscordIdBox, TemplateBox,
                     UpdateRepoBox, UpdateManifestBox
                 })
        {
            box.TextChanged += OnSettingChanged;
        }

        FriendCookieBox.PasswordChanged += OnSettingChanged;

    }

    private void OnSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var wasDirty = _dirty;
        var dirty = CaptureSnapshot() != _savedSnapshot;

        if (dirty)
            SetDirtyState(true);
        else
            SetDirtyState(false);

        if (dirty && !wasDirty)
            Runtime.Status("设置已修改，尚未保存");
    }

    private string CaptureSnapshot()
    {
        return string.Join("\u001F", new[]
        {
            (FastFlagCheck.IsChecked == true).ToString(),
            (RpcCheck.IsChecked == true).ToString(),
            (ModsCheck.IsChecked == true).ToString(),
            (AutoUpdateCheck.IsChecked == true).ToString(),
            (MinimizeCheck.IsChecked == true).ToString(),
            (AppUpdateCheck.IsChecked == true).ToString(),
            (LegacyArgsCheck.IsChecked == true).ToString(),
            (CleanLaunchCheck.IsChecked == true).ToString(),
            (HudCheck.IsChecked == true).ToString(),
            (HotkeyCheck.IsChecked == true).ToString(),
            (FriendMonitorCheck.IsChecked == true).ToString(),
            FriendCookieBox.Password.Trim(),
            ProxyBox.Text.Trim(),
            string.IsNullOrWhiteSpace(RobloxLocaleBox.Text) ? "en_us" : RobloxLocaleBox.Text.Trim(),
            string.IsNullOrWhiteSpace(GameLocaleBox.Text) ? "en_us" : GameLocaleBox.Text.Trim(),
            string.IsNullOrWhiteSpace(DiscordIdBox.Text) ? "1155498055195816006" : DiscordIdBox.Text.Trim(),
            string.IsNullOrWhiteSpace(TemplateBox.Text) ? LaunchHandler.DefaultArgsTemplate : TemplateBox.Text.Trim(),
            UpdateRepoBox.Text.Trim(),
            UpdateManifestBox.Text.Trim()
        });
    }

    private void SetDirtyState(bool dirty)
    {
        _dirty = dirty;
        UpdateSaveState();
    }

    private void UpdateSaveState()
    {
        SaveButton.IsEnabled = _dirty;
        DiscardButton.IsEnabled = _dirty;
        SaveStateDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,
            _dirty ? "DangerBrush" : "SuccessBrush");
        SaveStateText.Text = _dirty ? "有未保存的更改" : "所有更改已保存";
    }

    private void SaveChanges()
    {
        var settings = AppSettings.Current;

        settings.EnableFastFlags = FastFlagCheck.IsChecked == true;
        settings.EnableDiscordRpc = RpcCheck.IsChecked == true;
        settings.EnableMods = ModsCheck.IsChecked == true;
        settings.AutoUpdate = AutoUpdateCheck.IsChecked == true;
        settings.MinimizeOnLaunch = MinimizeCheck.IsChecked == true;
        settings.AutoCheckAppUpdate = AppUpdateCheck.IsChecked == true;
        settings.EnableFriendMonitor = FriendMonitorCheck.IsChecked == true;

        settings.UseLegacyArgs = LegacyArgsCheck.IsChecked == true;
        settings.CleanLaunch = CleanLaunchCheck.IsChecked == true;
        settings.ShowHud = HudCheck.IsChecked == true;
        settings.EnableHotkeys = HotkeyCheck.IsChecked == true;
        settings.ProxyUrl = ProxyBox.Text.Trim();
        settings.RobloxLocale = string.IsNullOrWhiteSpace(RobloxLocaleBox.Text) ? "en_us" : RobloxLocaleBox.Text.Trim();
        settings.GameLocale = string.IsNullOrWhiteSpace(GameLocaleBox.Text) ? "en_us" : GameLocaleBox.Text.Trim();
        settings.DiscordClientId = string.IsNullOrWhiteSpace(DiscordIdBox.Text) ? "1155498055195816006" : DiscordIdBox.Text.Trim();
        settings.LaunchArgsTemplate = string.IsNullOrWhiteSpace(TemplateBox.Text)
            ? LaunchHandler.DefaultArgsTemplate
            : TemplateBox.Text.Trim();
        settings.UpdateRepo = UpdateRepoBox.Text.Trim();
        settings.UpdateManifestUrl = UpdateManifestBox.Text.Trim();

        settings.Save();

        Accounts.RobloxAuth.ResetClient();
        MainWindow.Instance?.ApplyHudSetting();
        var cookie = FriendCookieBox.Password.Trim();

        if (!string.Equals(cookie, _savedCookie, StringComparison.Ordinal))
            FriendMonitor.SaveCookie(cookie);

        _savedCookie = cookie;
        MainWindow.Instance?.RefreshFriendMonitorSetting();

        _savedSnapshot = CaptureSnapshot();
        SetDirtyState(false);
        SaveStateText.Text = $"已保存 {DateTime.Now:HH:mm:ss}";

        Runtime.Status("设置已保存");
    }

    private async void CheckFriendMonitor_Click(object sender, RoutedEventArgs e)
    {
        if (IsDirty)
        {
            FriendMonitorStatus.Text = "请先点击底部「保存设置」，保存 Cookie 和开关后再检查";
            return;
        }

        FriendMonitorButton.IsEnabled = false;
        FriendMonitorStatus.Text = "正在检查好友列表…";

        try
        {
            FriendMonitorStatus.Text = MainWindow.Instance is null
                ? "启动器窗口尚未就绪"
                : await MainWindow.Instance.CheckFriendMonitorAsync(true);
        }
        finally
        {
            FriendMonitorButton.IsEnabled = true;
        }
    }

    private void ShellOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var startupOk = ShellIntegration.SetStartup(StartWithWindowsCheck.IsChecked == true);
        var shortcutOk = ShellIntegration.SetDesktopShortcut(DesktopShortcutCheck.IsChecked == true);

        if (!startupOk || !shortcutOk)
        {
            _loading = true;
            StartWithWindowsCheck.IsChecked = ShellIntegration.IsStartupEnabled();
            DesktopShortcutCheck.IsChecked = ShellIntegration.HasDesktopShortcut();
            _loading = false;
        }

        UpdateShellIntegrationStatus();
        Runtime.Status(startupOk && shortcutOk ? "系统集成设置已更新" : "系统集成设置失败，请查看日志");
    }

    private void UpdateShellIntegrationStatus()
    {
        ShellIntegrationStatus.Text =
            $"开机自启：{(ShellIntegration.IsStartupEnabled() ? "已开启" : "未开启")} · " +
            $"桌面快捷方式：{(ShellIntegration.HasDesktopShortcut() ? "已创建" : "未创建")}";
    }

    private void OnLauncherAuthChanged() =>
        Dispatcher.BeginInvoke(new Action(UpdateLauncherAccountStatus));

    private void UpdateLauncherAccountStatus()
    {
        if (LauncherAuthService.IsSignedIn && LauncherAuthService.Current is { } session)
        {
            var uid = session.Uid > 0 ? session.Uid.ToString() : "加载中";
            var title = string.IsNullOrWhiteSpace(session.Title) ? "未设置" : session.Title;
            LauncherAccountText.Text = $"当前已登录：{session.Username} · UID：{uid}\n称号：{title}";
            LauncherTitleBox.Text = session.Title;
            LauncherTitleBox.IsEnabled = true;
            LauncherTitleButton.IsEnabled = true;
            LauncherAuthButton.Content = "退出登录";
        }
        else
        {
            LauncherAccountText.Text = "当前：游客模式（未登录）";
            LauncherTitleBox.Text = string.Empty;
            LauncherTitleBox.IsEnabled = false;
            LauncherTitleButton.IsEnabled = false;
            LauncherAuthButton.Content = "登录 / 注册";
        }
    }

    private async void SaveLauncherTitle_Click(object sender, RoutedEventArgs e)
    {
        if (!LauncherAuthService.IsSignedIn)
        {
            MainWindow.Instance?.ShowAuthGate();
            return;
        }

        LauncherTitleButton.IsEnabled = false;

        try
        {
            var result = await LauncherAuthService.UpdateTitleAsync(LauncherTitleBox.Text);

            if (!result.Success)
            {
                AppDialog.Info(Window.GetWindow(this), "称号", result.Message);
                return;
            }

            Runtime.Status("称号已保存");
            UpdateLauncherAccountStatus();
        }
        finally
        {
            LauncherTitleButton.IsEnabled = LauncherAuthService.IsSignedIn;
        }
    }

    private async void LauncherAuth_Click(object sender, RoutedEventArgs e)
    {
        if (LauncherAuthService.IsSignedIn)
        {
            if (!AppDialog.Confirm(Window.GetWindow(this), "退出登录", "退出当前启动器账号？"))
                return;

            await LauncherAuthService.LogoutAsync();
            UpdateLauncherAccountStatus();
            MainWindow.Instance?.ShowAuthGate();
            Runtime.Status("已退出启动器账号");
            return;
        }

        MainWindow.Instance?.ShowAuthGate();
    }

    private void OpenRobloxLogin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "https://www.roblox.com/login",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Logger.Error("打开 Roblox 登录页失败", ex);
        }
    }

    /// <summary>离开设置页/关闭窗口前调用：有未保存修改就询问保存、不保存或取消。</summary>
    public bool ConfirmLeaveUnsaved(Window? owner)
    {
        if (!IsDirty) return true;

        var choice = AppDialog.AskSaveOrDiscard(owner ?? Window.GetWindow(this));

        switch (choice)
        {
            case SavePromptChoice.Save:
                SaveChanges();
                return true;

            case SavePromptChoice.Discard:
                LoadFromSettings();
                Runtime.Status("已放弃未保存的设置");
                return true;

            default:
                return false;
        }
    }

    public void SyncThemeBox()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(SyncThemeBox);
            return;
        }

        _loading = true;

        ThemeBox.SelectedIndex = ThemeManager.IndexOf(ThemeManager.Mode);

        _loading = false;
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;

        var mode = ThemeBox.SelectedIndex >= 0 && ThemeBox.SelectedIndex < ThemeManager.ThemeList.Count
            ? ThemeManager.ThemeList[ThemeBox.SelectedIndex].Mode
            : ThemeMode.System;

        ThemeManager.SetMode(mode);

        AppSettings.Current.ThemeMode = ThemeManager.ModeToSetting(mode);
        AppSettings.Current.Save();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        SaveChanges();
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        LoadFromSettings();
        Runtime.Status("已放弃未保存的设置");
    }

    private async void NetDiag_Click(object sender, RoutedEventArgs e)
    {
        DiagHint.Text = "正在诊断…";

        try
        {
            var report = await Diagnostics.NetDiagAsync();
            DiagHint.Text = "诊断完成";

            AppDialog.Info(Window.GetWindow(this), "网络诊断", report);
        }
        catch (Exception ex)
        {
            DiagHint.Text = $"诊断失败：{ex.Message}";
        }
    }

    private async void TestProxy_Click(object sender, RoutedEventArgs e)
    {
        var proxy = ProxyBox.Text.Trim();
        var oldProxy = AppSettings.Current.ProxyUrl;

        AppSettings.Current.ProxyUrl = proxy;

        ProxyStatus.Text = "正在测试…";

        Accounts.RobloxAuth.ResetClient();

        try
        {
            var result = await Accounts.RobloxAuth.LookupAsync("Roblox");

            ProxyStatus.Text = result.Reachable
                ? $"网络可用（{proxy}）：{result.Message}"
                : $"不通：{result.Message}";
        }
        finally
        {
            // 测试代理只验证当前输入，不偷偷保存设置
            AppSettings.Current.ProxyUrl = oldProxy;
            Accounts.RobloxAuth.ResetClient();
        }
    }

    private void OpenClientDir_Click(object sender, RoutedEventArgs e)
    {
        var dir = Paths.VersionsDir;

        if (!System.IO.Directory.Exists(dir))
        {
            DiagHint.Text = "没找到 Roblox 客户端目录";
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            DiagHint.Text = $"打开失败：{ex.Message}";
        }
    }

    private void KillClients_Click(object sender, RoutedEventArgs e)
    {
        var processes = System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta");

        if (processes.Length == 0)
        {
            DiagHint.Text = "没有运行中的 Roblox 客户端";
            return;
        }

        var confirmed = AppDialog.Confirm(Window.GetWindow(this), "结束 Roblox 客户端",
            $"结束 {processes.Length} 个运行中的 Roblox 客户端？未保存的进度可能丢失");

        if (!confirmed)
        {
            foreach (var process in processes) process.Dispose();
            return;
        }

        var killed = 0;

        foreach (var process in processes)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    killed++;
                }
            }
            catch
            {
                // 进程可能刚好退出或没有权限
            }
            finally
            {
                process.Dispose();
            }
        }

        DiagHint.Text = $"已结束 {killed} 个 Roblox 客户端";
        Runtime.Status(DiagHint.Text);
    }


    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        var settings = AppSettings.Current;

        if (string.IsNullOrWhiteSpace(settings.UpdateManifestUrl) && string.IsNullOrWhiteSpace(settings.UpdateRepo))
        {
            UpdateStatusText.Text = $"当前版本：v{UpdateChecker.LocalVersion}（未配置更新源）";
            AppDialog.Info(Window.GetWindow(this), "启动器更新",
                "还没有配置更新源。在下方填 GitHub 仓库（owner/repo）或自定义清单 URL");
            return;
        }

        try
        {
            UpdateStatusText.Text = "正在检查更新…";

            var info = await UpdateChecker.CheckAsync(settings);

            if (!UpdateChecker.IsNewer(info.Version, UpdateChecker.LocalVersion))
            {
                UpdateStatusText.Text = $"当前版本：v{UpdateChecker.LocalVersion}（已是最新）";
                return;
            }

            UpdateStatusText.Text = $"当前版本：v{UpdateChecker.LocalVersion} → 新版本 v{info.Version}";

            if (!AppDialog.Confirm(Window.GetWindow(this), "启动器更新",
                    $"发现新版本 v{info.Version}，现在下载并重启更新？"))
                return;

            UpdateStatusText.Text = "正在下载新版本…";
            var path = await UpdateChecker.DownloadAsync(info);
            UpdateChecker.ApplyAndRestart(path, @"D:\DSH\RxNeL\bin\Release\net8.0-windows\RxNeL.exe");
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"检查失败：{ex.Message}";
        }
    }



}
