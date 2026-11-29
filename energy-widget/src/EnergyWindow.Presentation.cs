using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace AntigravityEnergy;

public sealed partial class EnergyWindow
{
    private const double DragThresholdPx = 5;
    private const double SidebarInsetX = 8 - OuterPadding;
    private const double SidebarInsetY = OuterPadding - 46;
    private const int WmMouseActivate = 0x0021;
    private const int WmSettingChange = 0x001A;
    private const int WmDisplayChange = 0x007E;
    private const int MaNoActivate = 3;
    private const int SmSwapButton = 23;
    private const int VkLeftButton = 1;
    private const int VkRightButton = 2;

    private static readonly (uint First, uint Last)[] HostEvents =
    [
        (Native.EventSystemMinimizeStart, Native.EventSystemMinimizeEnd),
        (Native.EventObjectDestroy, Native.EventObjectHide),
        (Native.EventObjectLocationChange, Native.EventObjectLocationChange),
        (Native.EventObjectCloaked, Native.EventObjectUncloaked)
    ];

    // WinEvent hooks are installed and removed on the WPF message pump thread.
    private readonly IntPtr[] _hostHooks = new IntPtr[HostEvents.Length];
    private Native.WinEventDelegate? _winEvent;
    private IntPtr _foregroundHook;
    private IntPtr _hwnd;
    private IntPtr _hostHwnd;
    private uint _hostPid;
    private bool _hostMinimizing;
    private bool _raisedForHost;
    private HwndSource? _source;
    private ContextMenu? _cardMenu;
    private TrayControls? _tray;
    private bool _placing;
    private bool _placementQueued;
    private bool _rebindQueued;
    private bool _closed;
    private DateTime _nextTrackErrorUtc;
    private readonly DispatcherTimer _reconnectTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private readonly DispatcherTimer _pressTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly CancellationTokenSource _quotaLifetime = new();

    internal uint BoundHostPid { get; init; }

    private bool _pressing;
    private bool _dragging;
    private Action? _pressClick;
    private Point _pressCursor;
    private Point _pressWindow;

    internal async void Start()
    {
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        _source = HwndSource.FromHwnd(_hwnd);
        _source.AddHook(WindowMessage);
        Native.MakeNonActivatingToolWindow(_hwnd);
        SizeChanged += (_, _) => QueuePlacementRefresh();
        DpiChanged += (_, _) => QueuePlacementRefresh();

        _tray = new TrayControls(this);
        _winEvent = OnWinEvent;
        _reconnectTimer.Tick += (_, _) => SyncToHost(rebind: true);
        _pressTimer.Tick += (_, _) => PollCardPress();
        _reconnectTimer.Start();
        SyncToHost(rebind: true);
        _ctxTimer.Start();
        _pollTimer.Start();
        await RefreshAllAsync();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _reconnectTimer.Stop();
        _ctxTimer.Stop();
        StopQuotaRefresh();
        EndCardPress();
        if (_foregroundHook != IntPtr.Zero) Native.UnhookWinEvent(_foregroundHook);
        UnhookHostEvents();
        _source?.RemoveHook(WindowMessage);
        _tray?.Dispose();
        base.OnClosed(e);
    }

    internal void StopQuotaRefresh()
    {
        if (_quotaLifetime.IsCancellationRequested) return;
        _pollTimer.Stop();
        _quotaLifetime.Cancel();
        _quotaLifetime.Dispose();
    }

    private void UnhookHostEvents()
    {
        for (int i = 0; i < _hostHooks.Length; i++)
        {
            if (_hostHooks[i] != IntPtr.Zero) Native.UnhookWinEvent(_hostHooks[i]);
            _hostHooks[i] = IntPtr.Zero;
        }
    }

    private void UpdateHostBinding(IntPtr foreground)
    {
        if (_winEvent is null) return;
        if (_foregroundHook == IntPtr.Zero)
            _foregroundHook = Native.HookWindowEvents(Native.EventSystemForeground, Native.EventSystemForeground, _winEvent);

        var host = Native.FindHost(foreground, _hostHwnd, BoundHostPid);
        uint pid = 0;
        if (host != IntPtr.Zero) Native.GetWindowThreadProcessId(host, out pid);
        if (host != _hostHwnd || pid != _hostPid)
        {
            EndCardPress();
            _hostHwnd = host;
            _hostMinimizing = false;
        }
        if (pid != _hostPid)
        {
            UnhookHostEvents();
            _hostPid = pid;
        }
        if (pid == 0) return;
        for (int i = 0; i < _hostHooks.Length; i++)
        {
            if (_hostHooks[i] != IntPtr.Zero) continue;
            var (first, last) = HostEvents[i];
            _hostHooks[i] = Native.HookWindowEvents(first, last, _winEvent, pid);
        }
    }

    private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int objectId, int childId, uint threadId, uint eventTime)
    {
        if (_closed) return;
        if (eventType == Native.EventSystemForeground)
        {
            SyncToHost(rebind: true);
            return;
        }
        if (hwnd != _hostHwnd || hwnd == IntPtr.Zero || objectId != 0 || childId != 0) return;

        switch (eventType)
        {
            case Native.EventSystemMinimizeStart:
                _hostMinimizing = true;
                break;
            case Native.EventSystemMinimizeEnd:
                _hostMinimizing = false;
                break;
        }
        SyncToHost();
    }

    private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }
        if (message is WmDisplayChange or WmSettingChange) QueuePlacementRefresh();
        return IntPtr.Zero;
    }

    private void QueuePlacementRefresh(bool rebind = false)
    {
        if (_hwnd == IntPtr.Zero || _closed) return;
        _rebindQueued |= rebind;
        if (_placementQueued) return;
        _placementQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _placementQueued = false;
            bool refreshBinding = _rebindQueued;
            _rebindQueued = false;
            SyncToHost(refreshBinding);
        });
    }

    private void SyncToHost(bool rebind = false)
    {
        if (_hwnd == IntPtr.Zero || _closed) return;
        if (_placing)
        {
            QueuePlacementRefresh(rebind);
            return;
        }
        _placing = true;
        try
        {
            var foreground = Native.GetForegroundWindow();
            if (rebind) UpdateHostBinding(foreground);

            bool hostForeground = Native.IsWindowOrOwnedBy(foreground, _hostHwnd);
            bool cardMenuForeground = _cardMenu?.IsOpen == true && Native.IsWindowOrOwnedBy(foreground, _hwnd);
            bool hostAvailable = _hostHwnd != IntPtr.Zero && Native.IsWindow(_hostHwnd) &&
                Native.IsWindowVisible(_hostHwnd) && !Native.IsIconic(_hostHwnd) && !Native.IsCloaked(_hostHwnd);
            if (rebind && hostForeground && hostAvailable) _hostMinimizing = false;
            if (_settings.DisplayMode == WidgetDisplayMode.Hidden || _hostMinimizing ||
                !hostAvailable || (!hostForeground && !cardMenuForeground) ||
                !Native.TryGetHostGeometry(_hostHwnd, out var host))
            {
                EndCardPress();
                if (_cardMenu is not null) _cardMenu.IsOpen = false;
                if (IsVisible) Hide();
                SetForegroundLayer(false);
                return;
            }
            if (_dragging) return;

            var size = GetPlacementSize(host);
            var target = GetAnchoredPosition(host, size);
            MoveTo(ClampToWorkArea(target, size, host.WorkArea));
            if (!IsVisible)
            {
                SetForegroundLayer(true);
                Show();
            }
        }
        catch (Exception ex)
        {
            var now = DateTime.UtcNow;
            if (now < _nextTrackErrorUtc) return;
            _nextTrackErrorUtc = now.AddSeconds(30);
            Program.LogError(ex);
        }
        finally
        {
            _placing = false;
        }
    }

    private Size GetPlacementSize(Native.HostGeometry host)
    {
        double widgetScale = Native.GetDpiForWindow(_hwnd) / 96.0;
        bool onTargetMonitor = Native.GetMonitor(_hwnd) == host.Monitor && widgetScale > 0;
        if (onTargetMonitor && IsVisible && _rootGrid.IsArrangeValid &&
            Native.GetWindowRect(_hwnd, out var rect) && rect.Width > 0 && rect.Height > 0)
            return new Size(rect.Width, rect.Height);

        // WPF handles the HWND resize on WM_DPICHANGED. Project the measured DIPs
        // onto the destination monitor before moving, then align to the actual size.
        double scale = onTargetMonitor ? widgetScale : host.Scale;
        _rootGrid.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var desired = _rootGrid.DesiredSize;
        return new Size(Math.Ceiling(desired.Width * scale), Math.Ceiling(desired.Height * scale));
    }

    private Point GetAnchoredPosition(Native.HostGeometry host, Size size)
    {
        var frame = host.Frame;
        double scale = host.Scale;
        if (_settings.Anchor == "custom")
        {
            MigrateLegacyOffset(host, size);
            return new Point(frame.Left + (_settings.OffsetX ?? SidebarInsetX) * scale,
                             frame.Bottom + (_settings.OffsetY ?? SidebarInsetY) * scale - size.Height);
        }
        if (_settings.Anchor == AppSettings.DefaultAnchor)
        {
            return new Point(frame.Left + SidebarInsetX * scale,
                             frame.Bottom + SidebarInsetY * scale - size.Height);
        }

        var anchors = ComputeCornerAnchors(frame.Width / scale, frame.Height / scale, size.Width / scale, size.Height / scale);
        var offset = anchors.GetValueOrDefault(_settings.Anchor, anchors[AppSettings.DefaultAnchor]);
        return new Point(frame.Left + offset.X * scale, frame.Top + offset.Y * scale);
    }

    private void MigrateLegacyOffset(Native.HostGeometry host, Size size)
    {
        if (_settings.OffsetX.HasValue && _settings.OffsetY.HasValue) return;
        if (!_settings.CustomOffsetX.HasValue && !_settings.CustomOffsetY.HasValue) return;
        if (!Native.TryGetScreenClientRect(_hostHwnd, out var client)) return;

        double scale = host.Scale;
        _settings.OffsetX = _settings.CustomOffsetX.GetValueOrDefault() + (client.Left - host.Frame.Left) / scale;
        _settings.OffsetY = _settings.CustomOffsetY.GetValueOrDefault() + (client.Top + size.Height - host.Frame.Bottom) / scale;
        _settings.CustomOffsetX = _settings.CustomOffsetY = null;
        _settings.Save();
    }

    private static Point ClampToWorkArea(Point point, Size size, Native.Rect workArea) => new(
        Math.Clamp(point.X, workArea.Left, Math.Max(workArea.Left, workArea.Right - size.Width)),
        Math.Clamp(point.Y, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - size.Height)));

    private void MoveTo(Point point)
    {
        int x = (int)Math.Round(point.X);
        int y = (int)Math.Round(point.Y);
        if (Native.GetWindowRect(_hwnd, out var current) && current.Left == x && current.Top == y) return;

        const uint flags = Native.SwpNoSize | Native.SwpNoActivate | Native.SwpNoZOrder;
        if (!Native.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, flags))
            throw new Win32Exception();
    }

    private void SetForegroundLayer(bool raise)
    {
        if (_raisedForHost == raise) return;
        var layer = raise ? Native.HwndTopmost : Native.HwndNotTopmost;
        const uint flags = Native.SwpNoSize | Native.SwpNoMove | Native.SwpNoActivate;
        if (!Native.SetWindowPos(_hwnd, layer, 0, 0, 0, 0, flags))
            throw new Win32Exception();
        _raisedForHost = raise;
    }

    private WidgetDisplayMode VisibleMode =>
        _settings.DisplayMode == WidgetDisplayMode.Hidden ? _settings.ResumeMode : _settings.DisplayMode;

    private void UpdateCardMode()
    {
        bool folded = VisibleMode == WidgetDisplayMode.Collapsed;
        _capsuleView.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
        _compactView.Visibility = !folded && !_detailsOpen ? Visibility.Visible : Visibility.Collapsed;
        _detailsView.Visibility = !folded && _detailsOpen ? Visibility.Visible : Visibility.Collapsed;
        _cardShell.CornerRadius = new CornerRadius(folded ? 14 : 13);
    }

    private void ToggleFold()
    {
        var next = VisibleMode == WidgetDisplayMode.Expanded ? WidgetDisplayMode.Collapsed : WidgetDisplayMode.Expanded;
        _settings.ResumeMode = next;
        if (_settings.DisplayMode != WidgetDisplayMode.Hidden) _settings.DisplayMode = next;
        _detailsOpen = false;
        ApplyPresentationChange();
    }

    private void ToggleVisibility()
    {
        _settings.DisplayMode = _settings.DisplayMode == WidgetDisplayMode.Hidden ? _settings.ResumeMode : WidgetDisplayMode.Hidden;
        ApplyPresentationChange();
    }

    private void ApplyPresentationChange()
    {
        _settings.Save();
        UpdateCardMode();
        SyncToHost();
    }

    private void SelectAnchor(string anchor)
    {
        _settings.Anchor = anchor;
        _settings.OffsetX = _settings.OffsetY = null;
        _settings.CustomOffsetX = _settings.CustomOffsetY = null;
        _settings.Save();
        SyncToHost();
    }

    private Border MakeFoldButton()
    {
        var button = new Border
        {
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(5, 0, 5, 0),
            Background = EnergyPalette.Brush("#248884E0"),
            CornerRadius = new CornerRadius(5),
            ToolTip = "微缩折叠能量条",
            Child = MakeLabel("−", "#F4E2BC", 14, FontWeights.SemiBold, new Thickness(0))
        };
        button.MouseLeftButtonDown += (_, e) => BeginCardPress(e, ToggleFold);
        return button;
    }

    private void OnCardMouseDown(object sender, MouseButtonEventArgs e) =>
        BeginCardPress(e, VisibleMode == WidgetDisplayMode.Collapsed ? ToggleFold : () => ToggleDetails(!_detailsOpen));

    private void BeginCardPress(MouseButtonEventArgs e, Action click)
    {
        if (e.Handled || _hwnd == IntPtr.Zero || !Native.GetCursorPos(out var cursor) ||
            !Native.GetWindowRect(_hwnd, out var rect)) return;
        e.Handled = true;
        _pressing = true;
        _pressClick = click;
        _pressCursor = new Point(cursor.X, cursor.Y);
        _pressWindow = new Point(rect.Left, rect.Top);
        _cardShell.CaptureMouse();
        _pressTimer.Start();
    }

    private void OnCardMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressing && e.LeftButton == MouseButtonState.Pressed) UpdateCardDrag();
    }

    private void OnCardMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressing) return;
        e.Handled = true;
        CompleteCardPress();
    }

    private void PollCardPress()
    {
        if (!_pressing) return;
        // A non-foreground HWND may lose mouse messages when the cursor leaves it.
        int button = Native.GetSystemMetrics(SmSwapButton) != 0 ? VkRightButton : VkLeftButton;
        if (Native.GetAsyncKeyState(button) < 0) UpdateCardDrag();
        else CompleteCardPress();
    }

    private void UpdateCardDrag()
    {
        if (!Native.GetCursorPos(out var cursor)) return;
        var delta = new Point(cursor.X, cursor.Y) - _pressCursor;
        if (delta.LengthSquared >= DragThresholdPx * DragThresholdPx) _dragging = true;
        if (_dragging && Native.TryGetHostGeometry(_hostHwnd, out var host))
            MoveTo(ClampToWorkArea(_pressWindow + delta, GetPlacementSize(host), host.WorkArea));
    }

    private void CompleteCardPress()
    {
        UpdateCardDrag();
        bool dragged = _dragging;
        var click = _pressClick;
        EndCardPress();
        if (!dragged)
        {
            click?.Invoke();
            return;
        }
        if (!Native.TryGetHostGeometry(_hostHwnd, out var host) || !Native.GetWindowRect(_hwnd, out var rect)) return;
        _settings.Anchor = "custom";
        _settings.OffsetX = (rect.Left - host.Frame.Left) / host.Scale;
        _settings.OffsetY = (rect.Bottom - host.Frame.Bottom) / host.Scale;
        _settings.CustomOffsetX = _settings.CustomOffsetY = null;
        _settings.Save();
        SyncToHost();
    }

    private void CancelCardPress()
    {
        if (!_pressing) return;
        EndCardPress();
        QueuePlacementRefresh();
    }

    private void EndCardPress()
    {
        _pressing = _dragging = false;
        _pressClick = null;
        _pressTimer.Stop();
        if (_cardShell.IsMouseCaptured) _cardShell.ReleaseMouseCapture();
    }

    private sealed class TrayControls : IDisposable
    {
        private readonly Forms.NotifyIcon _icon;
        private readonly Forms.ContextMenuStrip _menu = new();

        public TrayControls(EnergyWindow window)
        {
            var visibility = _menu.Items.Add("");
            visibility.Click += (_, _) => window.ToggleVisibility();
            var fold = _menu.Items.Add("");
            fold.Click += (_, _) => window.ToggleFold();
            _menu.Items.Add("重置到主窗口左下角", null, (_, _) => window.SelectAnchor(AppSettings.DefaultAnchor));
            _menu.Items.Add(new Forms.ToolStripSeparator());
            _menu.Items.Add("退出能量条", null, (_, _) => window.Close());
            _menu.Opening += (_, _) =>
            {
                bool hidden = window._settings.DisplayMode == WidgetDisplayMode.Hidden;
                bool folded = window.VisibleMode == WidgetDisplayMode.Collapsed;
                visibility.Text = hidden ? "显示能量条" : "隐藏能量条";
                fold.Text = hidden
                    ? (folded ? "恢复时展开" : "恢复时微缩")
                    : (folded ? "展开能量条" : "微缩折叠");
            };
            _icon = new Forms.NotifyIcon
            {
                Text = "Antigravity 能量条",
                Icon = System.Drawing.SystemIcons.Information,
                ContextMenuStrip = _menu,
                Visible = true
            };
            _icon.MouseClick += (_, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left) window.ToggleVisibility();
            };
        }

        public void Dispose()
        {
            _icon.Dispose();
            _menu.Dispose();
        }
    }
}
