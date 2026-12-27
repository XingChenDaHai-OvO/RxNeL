using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RxNeL.Views;

/// <summary>
/// 「设置」总入口：把引擎（FastFlags）、内容（模组）、美化（字体/显卡）、通用、日志
/// 全部收进来，用左侧二级导航切换。主界面只保留「概览」和「设置」两项。
/// </summary>
public partial class SettingsHubView : UserControl
{
    private static readonly (string Key, string Title)[] Sections =
    {
        ("general", "通用"),
        ("takeover", "接管"),
        ("engine", "引擎"),
        ("content", "内容"),
        ("appearance", "美化"),
        ("log", "日志")
    };

    private readonly Dictionary<int, UserControl> _views = new();
    private readonly List<RadioButton> _buttons = new();

    private int _active = -1;

    public SettingsHubView()
    {
        InitializeComponent();
        BuildNav();
        SelectSection(0);
    }

    public int SectionCount => Sections.Length;

    public string SectionTitleAt(int index) =>
        index >= 0 && index < Sections.Length ? Sections[index].Title : "?";

    private void BuildNav()
    {
        for (var i = 0; i < Sections.Length; i++)
        {
            var button = new RadioButton
            {
                Content = Sections[i].Title,
                Style = (Style)FindResource("NavButton"),
                GroupName = "settings-nav",
                Height = 38,
                Margin = new Thickness(2, 2, 2, 2)
            };

            var index = i;
            button.Checked += (_, _) => SelectSection(index);

            SectionNav.Children.Add(button);
            _buttons.Add(button);
        }
    }

    private UserControl EnsureSection(int index)
    {
        if (_views.TryGetValue(index, out var existing)) return existing;

        UserControl view = index switch
        {
            0 => new SettingsView(),
            1 => new TakeoverView(),
            2 => new FlagsView(),
            3 => new ModsView(),
            4 => new AppearanceView(),
            _ => new LogView()
        };

        _views[index] = view;
        return view;
    }

    public void SelectSection(int index)
    {
        if (index < 0 || index >= Sections.Length) return;
        if (index == _active) return;

        // 从「通用」切走前提醒未保存的修改
        if (_active == 0 &&
            _views.TryGetValue(0, out var oldView) &&
            oldView is SettingsView oldSettings &&
            oldSettings.IsDirty &&
            !oldSettings.ConfirmLeaveUnsaved(Window.GetWindow(this)))
        {
            if (_active < _buttons.Count)
                _buttons[_active].IsChecked = true;
            return;
        }

        var direction = _active >= 0 && index > _active ? 1 : -1;
        var incoming = EnsureSection(index);
        SectionHost.Content = incoming;

        if (!IsAutomationRun)
            AnimateSectionIn(incoming, direction);

        if (index < _buttons.Count)
            _buttons[index].IsChecked = true;

        _active = index;
    }

    private static bool IsAutomationRun => Array.Exists(Environment.GetCommandLineArgs(),
        a => a.Equals("--uitest", StringComparison.OrdinalIgnoreCase) ||
             a.Equals("--perftest", StringComparison.OrdinalIgnoreCase));

    private static void AnimateSectionIn(UserControl view, int direction)
    {
        var duration = TimeSpan.FromMilliseconds(200);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        view.BeginAnimation(OpacityProperty, null);
        view.Opacity = 0;

        var scale = new ScaleTransform(0.985, 0.985);
        var translate = new TranslateTransform(direction * 16, 0);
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
            new DoubleAnimation(direction * 16, 0, duration) { EasingFunction = ease });
    }

    /// <summary>主页导航离开设置或关闭窗口时由 MainWindow 调用。</summary>
    public bool ConfirmSaveBeforeLeave()
    {
        if (_views.TryGetValue(0, out var view) &&
            view is SettingsView settings &&
            settings.IsDirty)
        {
            return settings.ConfirmLeaveUnsaved(Window.GetWindow(this));
        }

        return true;
    }

    public void SelectSectionForTest(string key)
    {
        for (var i = 0; i < Sections.Length; i++)
        {
            if (Sections[i].Key != key) continue;
            SelectSection(i);
            return;
        }
    }
}
