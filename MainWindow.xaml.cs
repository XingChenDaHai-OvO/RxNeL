using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Interop;
using RxNeL.Views;

namespace RxNeL;

public partial class MainWindow : Window
{
    public static MainWindow? Instance { get; private set; }

    public event Action? Ready;

    private static readonly (string Title, string Subtitle)[] NavItems =
    {
        ("概览", "Roblox 客户端状态"),
        ("功能", "最近玩过 / 充值 / 快捷启动"),
        ("账号", "记录并验证 Roblox 账号（仅存本机）"),
        ("设置", "通用 / 接管 / 引擎 / 内容 / 美化 / 日志")
    };

    // Segoe MDL2 Assets glyphs for the sidebar
    private static readonly string[] NavGlyphs = { "\uE80F", "\uE734", "\uE77B", "\uE713" };

    private readonly Dictionary<int, UserControl> _views = new();
    private readonly List<RadioButton> _navButtons = new();
    private readonly string? _initialUri;
    private int _activePage = -1;
    private bool _readyFired;

    private HudWindow? _hud;
    private HwndSource? _hotkeySource;
    private bool _autoUpdatePrompted;
    private UpdateInfo? _pendingUpdate;
    private DateTime _lastAutoUpdateCheckUtc = DateTime.MinValue;
    private DispatcherTimer? _friendTimer;
    private bool _friendCheckRunning;
    private DateTime _friendRetryAfterUtc = DateTime.MinValue;
    private const string UpdateTargetExe = @"D:\DSH\RxNeL\bin\Release\net8.0-windows\RxNeL.exe";
    private const int HotkeyShowMain = 0x9001;
    private const int HotkeyToggleHud = 0x9002;

    public MainWindow(string? initialUri = null)
    {
        InitializeComponent();

        Instance = this;
        _initialUri = initialUri;

        SidebarVersion.Text = $"{AppInfo.VersionLabel}   ·   rx core";

        BuildNav();

        ChannelBox.ItemsSource = new[] { "production", "ztrprod", "zfeatured", "zintegration", "zlive" };
        ChannelBox.SelectedItem = AppSettings.Current.Channel;
        ChannelBox.SelectionChanged += ChannelBox_SelectionChanged;

        Runtime.StatusChanged += text => Dispatcher.Invoke(() => StatusText.Text = text);

        ThemeManager.Changed += RefreshThemeChrome;
        SingleInstance.MessageReceived += OnIpcMessage;

        // 首页也推迟到窗口显示之后再建，尽量缩短"点了没反应"的时间
        RefreshThemeChrome();

        // 启动遮罩：同一个窗口内覆盖，避免再开一个窗口付 1 秒初始化
        LoadingOverlay.Visibility = Visibility.Visible;
        LoadingFill.Width = 6;

        Loaded += (_, _) =>
        {
            var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.6))
            {
                RepeatBehavior = RepeatBehavior.Forever
            };

            LoadingArc.BeginAnimation(RotateTransform.AngleProperty, spin);
        };

        Loaded += OnLoaded;
        SourceInitialized += OnSourceInitialized;
        SizeChanged += (_, _) => ApplyWindowCorners();
        StateChanged += (_, _) => ApplyWindowCorners();
        NavHost.SizeChanged += (_, _) => PositionNavIndicator(animate: false);

        // 最近玩过：启动后自动周期刷新；窗口被唤起时也顺带刷一次（有节流）
        RecentGames.StartAutoRefresh();
        Activated += (_, _) => _ = RecentGames.RefreshIfStaleAsync();

        Closing += (_, closingArgs) =>
        {
            if (SettingsHub is { } settingsHub && !settingsHub.ConfirmSaveBeforeLeave())
            {
                closingArgs.Cancel = true;
                return;
            }

            SingleInstance.MessageReceived -= OnIpcMessage;
            ThemeManager.Changed -= RefreshThemeChrome;

            if (_hotkeySource is not null)
            {
                NativeMethods.UnregisterHotKey(_hotkeySource.Handle, HotkeyShowMain);
                NativeMethods.UnregisterHotKey(_hotkeySource.Handle, HotkeyToggleHud);
                _hotkeySource.RemoveHook(HotkeyHook);
            }

            _hud?.Close();
        };
    }

    // ─────────────────────────── HUD / 热键 ───────────────────────────

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ApplyWindowCorners();

        if (!AppSettings.Current.EnableHotkeys) return;

        _hotkeySource = (HwndSource)PresentationSource.FromVisual(this)!;
        _hotkeySource.AddHook(HotkeyHook);

        // Ctrl+Alt+R 唤起启动器，Ctrl+Alt+H 切换 HUD
        NativeMethods.RegisterHotKey(_hotkeySource.Handle, HotkeyShowMain, 0x0002 | 0x0001, 0x52);
        NativeMethods.RegisterHotKey(_hotkeySource.Handle, HotkeyToggleHud, 0x0002 | 0x0001, 0x48);
    }

    private void ApplyWindowCorners()
    {
        var hwnd = new WindowInteropHelper(this).Handle;

        if (hwnd == IntPtr.Zero) return;

        WindowCorners.Apply(hwnd, (int)ActualWidth, (int)ActualHeight,
            WindowState == WindowState.Maximized);
    }

    private IntPtr HotkeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmHotkey = 0x0312;

        if (msg != WmHotkey) return IntPtr.Zero;

        switch (wParam.ToInt32())
        {
            case HotkeyShowMain:
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Show();
                Activate();
                handled = true;
                break;

            case HotkeyToggleHud:
                ToggleHud();
                handled = true;
                break;
        }

        return IntPtr.Zero;
    }

    public void ToggleHud()
    {
        if (_hud is { IsLoaded: true })
        {
            _hud.Close();
            _hud = null;
            AppSettings.Current.ShowHud = false;
            AppSettings.Current.Save();
            return;
        }

        _hud = new HudWindow();
        _hud.Closed += (_, _) => _hud = null;
        _hud.Show();

        AppSettings.Current.ShowHud = true;
        AppSettings.Current.Save();
    }

    public void ApplyHudSetting()
    {
        if (AppSettings.Current.ShowHud && _hud is null)
            ToggleHud();
        else if (!AppSettings.Current.ShowHud && _hud is not null)
            ToggleHud();
    }

    // ─────────────────────────── 构建 ───────────────────────────

    /// <summary>按需构建页面：启动只建「概览」，其余在空闲时预热。</summary>
    private UserControl EnsureView(int index)
    {
        if (_views.TryGetValue(index, out var existing)) return existing;

        UserControl view = index switch
        {
            0 => new LaunchView(),
            1 => new FeaturesView(),
            2 => new AccountsView(),
            _ => new SettingsHubView()
        };

        _views[index] = view;
        return view;
    }

    private void BuildNav()
    {
        for (var i = 0; i < NavItems.Length; i++)
        {
            var button = new RadioButton
            {
                Content = NavItems[i].Title,
                Tag = NavGlyphs[i % NavGlyphs.Length],
                Style = (Style)FindResource("SideNavButton"),
                ToolTip = NavItems[i].Subtitle,
                GroupName = "nav"
            };

            var index = i;
            button.Checked += (_, _) => SelectPage(index);

            NavPanel.Children.Add(button);
            _navButtons.Add(button);
        }
    }

    /// <summary>
    /// 在遮罩还盖着的时候把所有页面「显示一次 + 完成布局渲染」，
    /// 把首次切换的 100~700ms 成本挪到启动阶段（用户看到的是遮罩，不是卡顿）。
    /// </summary>
    public void PrewarmAllPages(Action<int, int>? progress = null)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();

        // 全量预热：每页现在都只有几十到一百毫秒，换来点击瞬开
        for (var i = 0; i < NavItems.Length; i++)
        {
            var pageWatch = System.Diagnostics.Stopwatch.StartNew();

            PageHost.Content = EnsureView(i);
            UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.Render);

            Logger.Info($"[预热] {NavItems[i].Title}: {pageWatch.ElapsedMilliseconds} ms");

            progress?.Invoke(i + 1, NavItems.Length);
        }

        SelectPage(0);
        UpdateLayout();
        Dispatcher.Invoke(() => { }, DispatcherPriority.Render);

        Logger.Info($"[预热] 全部页面完成: {watch.ElapsedMilliseconds} ms");
    }

    /// <summary>异步预热：每页之后让出一次消息循环，遮罩动画不会长时间僵住。</summary>
    public async Task PrewarmAllPagesAsync(Action<int, int>? progress = null)
    {
        for (var i = 0; i < NavItems.Length; i++)
        {
            PageHost.Content = EnsureView(i);
            UpdateLayout();

            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
            await Task.Delay(16);

            progress?.Invoke(i + 1, NavItems.Length);
        }

        SelectPage(0);
        UpdateLayout();

        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);

        Logger.Info("[预热] 全部页面完成（异步）");
    }

    /// <summary>只给截图/回归用：把启动遮罩重新显示出来。</summary>
    public void ShowLoadingForTest(string text, double progress)
    {
        LoadingOverlay.Visibility = Visibility.Visible;
        LoadingOverlay.Opacity = 1;
        SetLoadingStatus(text, progress);
    }

    public void SetLoadingStatus(string text, double progress)
    {
        LoadingStatus.Text = text;
        LoadingFill.Width = Math.Max(Math.Clamp(progress, 0, 1) * 260, 6);
    }

    /// <summary>截图/回归用：直接收起遮罩，不跑淡出动画。</summary>
    public void HideLoadingForTest()
    {
        LoadingArc.BeginAnimation(RotateTransform.AngleProperty, null);
        LoadingOverlay.BeginAnimation(OpacityProperty, null);
        LoadingOverlay.Visibility = Visibility.Collapsed;
    }

    public void CompleteLoading()
    {
        LoadingArc.BeginAnimation(RotateTransform.AngleProperty, null);

        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(140));
        fade.Completed += (_, _) => LoadingOverlay.Visibility = Visibility.Collapsed;

        LoadingOverlay.BeginAnimation(OpacityProperty, fade);
    }

    public int PageCount => NavItems.Length;

    public UserControl? PageView(int index) => _views.TryGetValue(index, out var view) ? view : null;

    public SettingsHubView? SettingsHub =>
        _views.Count > 3 ? _views[3] as SettingsHubView : null;

    public string PageNameAt(int index) => index >= 0 && index < NavItems.Length ? NavItems[index].Title : "?";

    public void SelectPage(int index)
    {
        if (index < 0 || index >= NavItems.Length) return;

        if (_activePage == 3 && index != 3 &&
            SettingsHub is { } hub &&
            !hub.ConfirmSaveBeforeLeave())
        {
            if (_activePage < _navButtons.Count)
                _navButtons[_activePage].IsChecked = true;
            return;
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();

        var nextView = EnsureView(index);
        var direction = _activePage >= 0 && index > _activePage ? 1 : -1;

        if (!ReferenceEquals(PageHost.Content, nextView))
        {
            PageHost.Content = nextView;

            if (!IsAutomationRun)
                AnimatePageIn(nextView, direction);
        }

        PageTitle.Text = NavItems[index].Title;
        PageSubtitle.Text = NavItems[index].Subtitle;

        if (index < _navButtons.Count)
            _navButtons[index].IsChecked = true;

        _activePage = index;
        UpdateNavIndicator();

        Logger.Info($"[切页] {NavItems[index].Title}: {watch.ElapsedMilliseconds} ms");
    }

    private void UpdateNavIndicator(bool animate = true) => PositionNavIndicator(animate);

    private void PositionNavIndicator(bool animate)
    {
        if (_activePage < 0 || _activePage >= _navButtons.Count) return;

        var target = _navButtons[_activePage];

        if (target.ActualWidth <= 0 || NavHost.ActualWidth <= 0) return;

        var point = target.TranslatePoint(new Point(0, 0), NavHost);

        if (double.IsNaN(point.X)) return;

        NavIndicator.Visibility = Visibility.Visible;
        NavIndicator.Height = target.ActualHeight;

        if (IsAutomationRun || !animate || NavIndicator.ActualWidth <= 0)
        {
            NavIndicator.BeginAnimation(FrameworkElement.WidthProperty, null);
            NavIndicatorTransform.BeginAnimation(TranslateTransform.XProperty, null);
            NavIndicator.Width = target.ActualWidth;
            NavIndicatorTransform.X = point.X;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(240);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        NavIndicator.BeginAnimation(FrameworkElement.WidthProperty,
            new DoubleAnimation(target.ActualWidth, duration) { EasingFunction = ease });
        NavIndicatorTransform.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(point.X, duration) { EasingFunction = ease });
    }

    private static bool IsAutomationRun => Array.Exists(Environment.GetCommandLineArgs(),
        a => a.Equals("--uitest", StringComparison.OrdinalIgnoreCase) ||
             a.Equals("--perftest", StringComparison.OrdinalIgnoreCase));

    private static void AnimatePageIn(UserControl view, int direction)
    {
        var duration = TimeSpan.FromMilliseconds(240);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        view.BeginAnimation(OpacityProperty, null);
        view.Opacity = 0;

        var scale = new ScaleTransform(0.985, 0.985);
        var translate = new TranslateTransform(direction * 18, 8);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);
        view.RenderTransformOrigin = new Point(0.5, 0.5);
        view.RenderTransform = group;

        view.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.985, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.985, 1, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(direction * 18, 0, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(8, 0, duration) { EasingFunction = ease });
    }

    // ─────────────────────────── 生命周期 ───────────────────────────

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (_readyFired) return;
        _readyFired = true;

        // 等一帧渲染完成，再让 App 关掉遮罩
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        Ready?.Invoke();

        ApplyHudSetting();
        ApplyBackdrop();
        ApplyWindowCorners();
        PositionNavIndicator(animate: false);

        if (!Array.Exists(Environment.GetCommandLineArgs(),
                a => a.Equals("--uitest", StringComparison.OrdinalIgnoreCase) ||
                     a.Equals("--perftest", StringComparison.OrdinalIgnoreCase)))
        {
            _ = CheckForUpdatesAfterStartupAsync();
            RefreshFriendMonitorSetting();
            _ = InitializeAuthGateAsync();
        }


        if (!string.IsNullOrWhiteSpace(_initialUri))
            await LaunchUriAsync(_initialUri!);
    }

    private async Task InitializeAuthGateAsync()
    {
        await Task.Delay(350);

        if (IsAutomationRun) return;

        if (await LauncherAuthService.TryRestoreAsync()) return;

        ShowAuthGate();
    }

    public void ShowAuthGate()
    {
        AuthOverlay.Visibility = Visibility.Visible;
        AuthStatusText.Text = "用户名只能包含文字和数字，不能带符号；也可以暂不注册直接使用。";
        AuthStatusText.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        AuthPasswordBox.Clear();
        AuthRobloxPasswordBox.Clear();

        Accounts.AccountVault.Load();

        if (Accounts.AccountVault.Primary is { } primary)
        {
            if (string.IsNullOrWhiteSpace(AuthUsernameBox.Text))
                AuthUsernameBox.Text = primary.Username;

            if (string.IsNullOrWhiteSpace(AuthRobloxUserBox.Text))
                AuthRobloxUserBox.Text = primary.Username;
        }

        if (!IsAutomationRun)
        {
            var duration = TimeSpan.FromMilliseconds(220);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var scale = new ScaleTransform(0.96, 0.96);

            AuthOverlay.BeginAnimation(OpacityProperty, null);
            AuthOverlay.Opacity = 0;
            AuthCard.RenderTransform = scale;
            AuthOverlay.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,
                new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
        }
        else
        {
            AuthOverlay.Opacity = 1;
            AuthCard.RenderTransform = Transform.Identity;
        }

        Dispatcher.BeginInvoke(new Action(() => AuthUsernameBox.Focus()), DispatcherPriority.Input);
    }

    private void HideAuthGate(bool animate = true)
    {
        if (AuthOverlay.Visibility != Visibility.Visible) return;

        if (!animate || IsAutomationRun)
        {
            AuthOverlay.Visibility = Visibility.Collapsed;
            return;
        }

        var fade = new DoubleAnimation(AuthOverlay.Opacity, 0, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) =>
        {
            AuthOverlay.BeginAnimation(OpacityProperty, null);
            AuthOverlay.Visibility = Visibility.Collapsed;
        };
        AuthOverlay.BeginAnimation(OpacityProperty, fade);
    }

    public void ShowAuthGateForTest()
    {
        AuthOverlay.Visibility = Visibility.Visible;
        AuthOverlay.Opacity = 1;
        AuthCard.RenderTransform = Transform.Identity;
        AuthUsernameBox.Text = "DemoUser";
        AuthPasswordBox.Password = "DemoPass123";
        AuthRobloxUserBox.Text = "DemoRoblox";
        AuthRobloxPasswordBox.Password = "DemoRobloxPass";
        AuthStatusText.Text = "用户名只能包含文字和数字，不能带符号；Roblox 账号和密码可选。";
    }

    public void HideAuthGateForTest() => AuthOverlay.Visibility = Visibility.Collapsed;

    private void AuthSkip_Click(object sender, RoutedEventArgs e)
    {
        HideAuthGate();
        Runtime.Status("以游客模式继续，可在设置 → 启动器账号中登录或注册");
    }

    private async void AuthLogin_Click(object sender, RoutedEventArgs e)
    {
        var username = AuthUsernameBox.Text.Trim();
        var password = AuthPasswordBox.Password;

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            SetAuthStatus("请填写用户名和密码", true);
            return;
        }

        SetAuthBusy(true);
        SetAuthStatus("正在登录…", false);

        try
        {
            var result = await LauncherAuthService.LoginAsync(username, password);

            if (!result.Success)
            {
                SetAuthStatus(result.Message, true);
                return;
            }

            var robloxSaved = SaveOptionalRobloxAccount();
            HideAuthGate();
            Runtime.Status(robloxSaved
                ? $"已登录 {result.Session?.Username}，Roblox 账号已保存为主账号"
                : $"已登录 {result.Session?.Username}");
        }
        catch (Exception ex)
        {
            Logger.Warn($"启动器登录失败：{ex.Message}");
            SetAuthStatus("登录失败，请检查网络后重试", true);
        }
        finally
        {
            SetAuthBusy(false);
        }
    }

    private async void AuthRegister_Click(object sender, RoutedEventArgs e)
    {
        var username = AuthUsernameBox.Text.Trim();
        var password = AuthPasswordBox.Password;
        var robloxUsername = AuthRobloxUserBox.Text.Trim();

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            SetAuthStatus("请填写用户名和密码", true);
            return;
        }

        SetAuthBusy(true);
        SetAuthStatus("正在注册…", false);

        try
        {
            var result = await LauncherAuthService.RegisterAsync(username, password, robloxUsername);

            if (!result.Success)
            {
                SetAuthStatus(result.Message, true);
                return;
            }

            var robloxSaved = SaveOptionalRobloxAccount();
            AuthPasswordBox.Clear();
            HideAuthGate();
            Runtime.Status(robloxSaved
                ? $"注册成功，{result.Session?.Username} 已登录，Roblox 账号已保存为主账号"
                : $"注册成功，{result.Session?.Username} 已登录");
        }
        catch (Exception ex)
        {
            Logger.Warn($"启动器注册失败：{ex.Message}");
            SetAuthStatus("注册失败，请检查网络后重试", true);
        }
        finally
        {
            SetAuthBusy(false);
        }
    }

    private void SetAuthBusy(bool busy)
    {
        AuthLoginButton.IsEnabled = !busy;
        AuthRegisterButton.IsEnabled = !busy;
        AuthSkipButton.IsEnabled = !busy;
    }

    private void SetAuthStatus(string text, bool error)
    {
        AuthStatusText.Text = text;
        AuthStatusText.SetResourceReference(TextBlock.ForegroundProperty, error ? "DangerBrush" : "MutedBrush");
    }

    private bool SaveOptionalRobloxAccount()
    {
        var username = AuthRobloxUserBox.Text.Trim();
        var password = AuthRobloxPasswordBox.Password;

        if (string.IsNullOrWhiteSpace(username)) return false;

        Accounts.AccountVault.Load();
        var existing = Accounts.AccountVault.Find(username);
        var record = Accounts.AccountVault.AddOrUpdate(
            username, password, existing?.Status ?? "本地添加");

        Accounts.AccountVault.SetPrimary(record);
        AuthRobloxPasswordBox.Clear();
        return true;
    }

    private async Task CheckForUpdatesAfterStartupAsync()
    {
        if (!AppSettings.Current.AutoCheckAppUpdate) return;

        await Task.Delay(2000);

        await CheckForUpdatesAsync();
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_autoUpdatePrompted) return;
        if ((DateTime.UtcNow - _lastAutoUpdateCheckUtc).TotalMinutes < 5) return;

        _lastAutoUpdateCheckUtc = DateTime.UtcNow;

        try
        {
            var info = await UpdateChecker.CheckAsync(AppSettings.Current);

            if (!UpdateChecker.IsNewer(info.Version, UpdateChecker.LocalVersion))
                return;

            await Dispatcher.InvokeAsync(() => ShowUpdatePrompt(info));
        }
        catch (Exception ex)
        {
            Logger.Info($"自动检查更新失败：{ex.Message}");
        }
    }

    private void ShowUpdatePrompt(UpdateInfo info)
    {
        if (_autoUpdatePrompted) return;
        _autoUpdatePrompted = true;

        _pendingUpdate = info;
        UpdateToastTitle.Text = $"发现新版本 v{info.Version}";
        UpdateToastMessage.Text = $"当前版本 v{UpdateChecker.LocalVersion}，新版本已就绪";
        UpdateToastNow.Content = "立即更新";
        UpdateToastNow.IsEnabled = true;
        ShowUpdateToast();
    }

    private void ShowUpdateToast()
    {
        UpdateToast.Visibility = Visibility.Visible;

        if (IsAutomationRun)
        {
            UpdateToast.Opacity = 1;
            UpdateToast.RenderTransform = Transform.Identity;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(260);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var scale = new ScaleTransform(0.96, 0.96);
        var translate = new TranslateTransform(36, 18);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);

        UpdateToast.BeginAnimation(OpacityProperty, null);
        UpdateToast.Opacity = 0;
        UpdateToast.RenderTransformOrigin = new Point(1, 1);
        UpdateToast.RenderTransform = group;

        UpdateToast.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(36, 0, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(18, 0, duration) { EasingFunction = ease });
    }

    public void ShowUpdateToastForTest()
    {
        UpdateToastTitle.Text = "发现新版本 v5.11.0";
        UpdateToastMessage.Text = "当前版本 v5.10.0，新版本已就绪";
        UpdateToastNow.Content = "立即更新";
        UpdateToast.Visibility = Visibility.Visible;
        UpdateToast.Opacity = 1;
        UpdateToast.RenderTransform = Transform.Identity;
    }

    public void HideUpdateToastForTest() => UpdateToast.Visibility = Visibility.Collapsed;

    private void HideUpdateToast(bool animate = true)
    {
        if (UpdateToast.Visibility != Visibility.Visible) return;

        if (!animate || IsAutomationRun)
        {
            UpdateToast.Visibility = Visibility.Collapsed;
            return;
        }

        var fade = new DoubleAnimation(UpdateToast.Opacity, 0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) =>
        {
            UpdateToast.BeginAnimation(OpacityProperty, null);
            UpdateToast.Visibility = Visibility.Collapsed;
        };

        UpdateToast.BeginAnimation(OpacityProperty, fade);
    }

    private void UpdateToastClose_Click(object sender, RoutedEventArgs e) => HideUpdateToast();

    private void UpdateToastLater_Click(object sender, RoutedEventArgs e)
    {
        HideUpdateToast();
        Runtime.Status("稍后提醒更新");
    }

    private async void UpdateToastNow_Click(object sender, RoutedEventArgs e)
    {
        var info = _pendingUpdate;

        if (info is null) return;

        UpdateToastNow.IsEnabled = false;
        UpdateToastNow.Content = "更新中…";
        UpdateToastMessage.Text = "正在下载启动器更新…";
        Runtime.Status("正在下载启动器更新…");

        try
        {
            var path = await UpdateChecker.DownloadAsync(info);
            HideUpdateToast(false);
            UpdateChecker.ApplyAndRestart(path, UpdateTargetExe);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            Logger.Error("自动更新失败", ex);
            UpdateToastNow.IsEnabled = true;
            UpdateToastNow.Content = "重试";
            UpdateToastTitle.Text = "更新失败";
            UpdateToastMessage.Text = ex.Message;
            Runtime.Status($"更新失败：{ex.Message}");
        }
    }

    public void RefreshFriendMonitorSetting()
    {
        if (!AppSettings.Current.EnableFriendMonitor || IsAutomationRun)
        {
            _friendTimer?.Stop();
            return;
        }

        if (_friendTimer is null)
        {
            _friendTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
            _friendTimer.Tick += FriendTimer_Tick;
        }

        if (!_friendTimer.IsEnabled)
        {
            _friendTimer.Start();
            _ = DelayedFriendCheckAsync();
        }
    }

    private async Task DelayedFriendCheckAsync()
    {
        await Task.Delay(8000);

        if (AppSettings.Current.EnableFriendMonitor)
            await CheckFriendMonitorAsync(manual: false);
    }

    private async void FriendTimer_Tick(object? sender, EventArgs e) =>
        await CheckFriendMonitorAsync(manual: false);

    public async Task<string> CheckFriendMonitorAsync(bool manual)
    {
        if (_friendCheckRunning) return "正在检查好友列表…";
        if (!manual && !AppSettings.Current.EnableFriendMonitor) return "好友提醒已关闭";
        if (!manual && DateTime.UtcNow < _friendRetryAfterUtc) return "稍后自动重试";

        Accounts.AccountVault.Load();
        var primary = Accounts.AccountVault.Primary;

        if (primary is null)
        {
            const string message = "还没有主账号，先到「账号」页添加";
            if (manual) AppDialog.Info(this, "好友提醒", message);
            return message;
        }

        _friendCheckRunning = true;

        try
        {
            Runtime.Status("正在检查好友列表…");
            var result = await FriendMonitor.CheckAsync(primary);

            if (result.Error is not null)
            {
                _friendRetryAfterUtc = DateTime.UtcNow.AddMinutes(15);
                Logger.Warn($"好友检查失败：{result.Error}");
                Runtime.Status(result.StatusText);
                if (manual) AppDialog.Info(this, "好友提醒", result.StatusText);
                return result.StatusText;
            }

            _friendRetryAfterUtc = DateTime.MinValue;
            Runtime.Status(result.StatusText);

            if (result.Removed.Count > 0)
                ShowFriendToast(result.Removed);

            return result.StatusText;
        }
        catch (Exception ex)
        {
            _friendRetryAfterUtc = DateTime.UtcNow.AddMinutes(15);
            Logger.Warn($"好友检查异常：{ex.Message}");
            const string message = "好友检查出现异常，稍后会自动重试";
            Runtime.Status(message);
            if (manual) AppDialog.Error(this, "好友提醒", ex.Message);
            return message;
        }
        finally
        {
            _friendCheckRunning = false;
        }
    }

    public void ShowFriendToast(List<FriendEntry> removed)
    {
        var names = removed
            .Select(f => f.Display)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();

        if (names.Count == 0) return;

        var text = names.Count == 1
            ? $"{names[0]} 已不在你的好友列表中，可能把你删除了。"
            : names.Count <= 3
                ? $"{string.Join("、", names)} 已不在你的好友列表中。"
                : $"{string.Join("、", names.Take(3))} 等 {names.Count} 位好友已不在你的好友列表中。";

        FriendToastTitle.Text = "好友变动提醒";
        FriendToastMessage.Text = text;
        FriendToast.Visibility = Visibility.Visible;

        if (IsAutomationRun)
        {
            FriendToast.Opacity = 1;
            FriendToast.RenderTransform = Transform.Identity;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(260);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var scale = new ScaleTransform(0.96, 0.96);
        var translate = new TranslateTransform(36, 18);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(translate);

        FriendToast.BeginAnimation(OpacityProperty, null);
        FriendToast.Opacity = 0;
        FriendToast.RenderTransformOrigin = new Point(1, 1);
        FriendToast.RenderTransform = group;

        FriendToast.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.96, 1, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(36, 0, duration) { EasingFunction = ease });
        translate.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(18, 0, duration) { EasingFunction = ease });
    }

    public void ShowFriendToastForTest()
    {
        FriendToastTitle.Text = "好友变动提醒";
        FriendToastMessage.Text = "小明 已不在你的好友列表中，可能把你删除了。";
        FriendToast.Visibility = Visibility.Visible;
        FriendToast.Opacity = 1;
        FriendToast.RenderTransform = Transform.Identity;
    }

    public void HideFriendToastForTest() => FriendToast.Visibility = Visibility.Collapsed;

    private void HideFriendToast(bool animate = true)
    {
        if (FriendToast.Visibility != Visibility.Visible) return;

        if (!animate || IsAutomationRun)
        {
            FriendToast.Visibility = Visibility.Collapsed;
            return;
        }

        var fade = new DoubleAnimation(FriendToast.Opacity, 0, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        fade.Completed += (_, _) =>
        {
            FriendToast.BeginAnimation(OpacityProperty, null);
            FriendToast.Visibility = Visibility.Collapsed;
        };

        FriendToast.BeginAnimation(OpacityProperty, fade);
    }

    private void FriendToastClose_Click(object sender, RoutedEventArgs e) => HideFriendToast();

    private void OnIpcMessage(string message)
    {
        Dispatcher.Invoke(() =>
        {
            if (message == SingleInstance.ShowCommand)
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                return;
            }

            _ = LaunchUriAsync(message);
        });
    }

    // ─────────────────────────── 顶栏 ───────────────────────────

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void MinButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaxButton_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        var next = ThemeManager.IsDark ? ThemeMode.Light : ThemeMode.Dark;
        ThemeManager.SetMode(next);

        AppSettings.Current.ThemeMode = ThemeManager.ModeToSetting(next);
        AppSettings.Current.Save();

        if (PageHost.Content is SettingsView settings)
            settings.SyncThemeBox();
    }

    /// <summary>应用自定义背景：图片铺满 + 遮罩，并把面板刷成半透明让图透出来。</summary>
    public void ApplyBackdrop()
    {
        var path = AppSettings.Current.BackgroundImage;

        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
        {
            BackdropLayer.Visibility = Visibility.Collapsed;
            BackdropImage.Source = null;

            foreach (var key in new[] { "WindowBrush", "SidebarBrush", "SurfaceBrush", "SurfaceAltBrush", "BorderBrush",
                                        "TextBrush", "MutedBrush", "AccentSoftBrush" })
                Resources.Remove(key);

            LoadingOverlay.SetResourceReference(Border.BackgroundProperty, "WindowBrush");
            return;
        }

        try
        {
            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 1600;
            bitmap.EndInit();
            bitmap.Freeze();

            BackdropImage.Source = bitmap;
            BackdropLayer.Visibility = Visibility.Visible;

            var dim = Math.Clamp(AppSettings.Current.BackgroundDim, 0, 80) / 100.0;

            // 有背景图时统一走"深色玻璃"：遮罩变暗、文字转浅色，
            // 否则浅色主题的深色文字压在任意图片上会看不清。
            BackdropDim.Opacity = dim;
            BackdropDim.Background = Brushes.Black;

            Resources["WindowBrush"] = new SolidColorBrush(Color.FromArgb(0x2E, 0x07, 0x0B, 0x0C));
            Resources["SidebarBrush"] = new SolidColorBrush(Color.FromArgb(0xC8, 0x0A, 0x10, 0x12));
            Resources["SurfaceBrush"] = new SolidColorBrush(Color.FromArgb(0xE8, 0x0C, 0x12, 0x14));
            Resources["SurfaceAltBrush"] = new SolidColorBrush(Color.FromArgb(0xDD, 0x11, 0x1A, 0x1C));
            Resources["BorderBrush"] = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
            Resources["AccentSoftBrush"] = new SolidColorBrush(Color.FromArgb(0x3A, 0x3B, 0xE3, 0xA5));
            Resources["TextBrush"] = new SolidColorBrush(Color.FromRgb(0xE9, 0xF6, 0xF1));
            Resources["MutedBrush"] = new SolidColorBrush(Color.FromRgb(0xBE, 0xD6, 0xCE));

            // 启动遮罩保持不透明，否则背景图下会透出后面的页面
            LoadingOverlay.Background = new SolidColorBrush(Color.FromRgb(0x07, 0x0C, 0x10));
        }
        catch (Exception ex)
        {
            Logger.Warn($"背景图加载失败：{ex.Message}");
            BackdropLayer.Visibility = Visibility.Collapsed;
        }
    }

    private void RefreshThemeChrome()
    {
        ThemeButton.Content = ThemeManager.IsDark ? "浅色" : "深色";
        ApplyBackdrop();
    }

    private void ChannelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChannelBox.SelectedItem is not string channel) return;

        Runtime.Channel = channel;
        AppSettings.Current.Channel = channel;
        AppSettings.Current.Save();

        Runtime.Status($"已切换频道：{channel}");
    }

    private async void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        await LaunchFlow.RunAsync(this, null);
    }

    // ─────────────────────────── 状态 ───────────────────────────

    public void SetStatus(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => SetStatus(text));
            return;
        }

        StatusText.Text = text;
    }

    public void SetProgress(double? percent)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => SetProgress(percent));
            return;
        }

        if (percent is null)
        {
            StatusProgress.Visibility = Visibility.Collapsed;
            StatusProgress.Value = 0;
            return;
        }

        StatusProgress.Visibility = Visibility.Visible;
        StatusProgress.Value = Math.Clamp(percent.Value, 0, 100);
    }

    // ─────────────────────────── 启动 URI ───────────────────────────

    public async Task LaunchUriAsync(string uri)
    {
        if (!LaunchHandler.TryParse(uri, out var target, out var error))
        {
            SetStatus($"启动 URI 无效：{error}");
            return;
        }

        await LaunchFlow.RunAsync(this, target);
    }
}
