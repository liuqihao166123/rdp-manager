using System.Windows;
using System.Windows.Input;

namespace RemoteDesktopManager.App;

/// <summary>
/// 区分"键盘导航获得焦点"与"鼠标点击获得焦点"。
///
/// WPF 的 <see cref="UIElement.IsKeyboardFocused"/> 在鼠标点击后同样为 true，
/// 直接拿它驱动焦点环会让用户点一下就留下一个圈。这里在应用级监听最后一次
/// 输入来自键盘还是指针，只有键盘导航时才把 <see cref="ShowFocusVisualProperty"/>
/// 置为 true，供控件模板的触发器使用。
/// </summary>
public static class FocusVisual
{
    private static bool _lastInputWasKeyboard;
    private static bool _hooked;

    private static readonly DependencyPropertyKey ShowFocusVisualPropertyKey =
        DependencyProperty.RegisterAttachedReadOnly(
            "ShowFocusVisual",
            typeof(bool),
            typeof(FocusVisual),
            new PropertyMetadata(false));

    /// <summary>元素当前是否应显示键盘焦点视觉效果。</summary>
    public static readonly DependencyProperty ShowFocusVisualProperty =
        ShowFocusVisualPropertyKey.DependencyProperty;

    public static bool GetShowFocusVisual(DependencyObject element) =>
        (bool)element.GetValue(ShowFocusVisualProperty);

    /// <summary>
    /// 在需要区分焦点来源的元素上设为 true（通常在控件模板里），
    /// 该元素随后会根据最后一次输入设备维护 ShowFocusVisual。
    /// </summary>
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(FocusVisual),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;

        if ((bool)e.NewValue)
        {
            EnsureHooked();
            element.GotKeyboardFocus += OnGotKeyboardFocus;
            element.LostKeyboardFocus += OnLostKeyboardFocus;
        }
        else
        {
            element.GotKeyboardFocus -= OnGotKeyboardFocus;
            element.LostKeyboardFocus -= OnLostKeyboardFocus;
            element.SetValue(ShowFocusVisualPropertyKey, false);
        }
    }

    /// <summary>
    /// 全局记录最后一次输入来源。用 Preview（隧道）事件，保证在焦点事件之前更新，
    /// 且不受控件是否把事件标记为已处理影响。
    /// </summary>
    private static void EnsureHooked()
    {
        if (_hooked) return;
        _hooked = true;

        EventManager.RegisterClassHandler(typeof(UIElement),
            UIElement.PreviewKeyDownEvent,
            new KeyEventHandler((_, e) =>
            {
                // 只有导航键才算"键盘操作"；空格/回车是激活控件，不应点亮焦点环。
                _lastInputWasKeyboard = e.Key is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down
                    or Key.Home or Key.End or Key.PageUp or Key.PageDown;
            }), true);

        EventManager.RegisterClassHandler(typeof(UIElement),
            UIElement.PreviewMouseDownEvent,
            new MouseButtonEventHandler((_, _) => _lastInputWasKeyboard = false), true);

        EventManager.RegisterClassHandler(typeof(UIElement),
            UIElement.PreviewStylusDownEvent,
            new StylusDownEventHandler((_, _) => _lastInputWasKeyboard = false), true);
    }

    private static void OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is UIElement element)
            element.SetValue(ShowFocusVisualPropertyKey, _lastInputWasKeyboard);
    }

    private static void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is UIElement element)
            element.SetValue(ShowFocusVisualPropertyKey, false);
    }
}
