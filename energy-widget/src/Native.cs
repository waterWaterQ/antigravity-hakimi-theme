using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AntigravityEnergy;

public static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X, Y;
    }

    public delegate bool EnumProc(IntPtr hwnd, IntPtr data);
    public delegate void WinEventDelegate(IntPtr hook, uint eventType, IntPtr hwnd, int objectId, int childId, uint threadId, uint eventTime);

    public readonly record struct HostGeometry(Rect Frame, Rect WorkArea, IntPtr Monitor, double Scale);

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobBasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobIoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobExtendedLimits
    {
        public JobBasicLimits Basic;
        public JobIoCounters Io;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    public const int GwlExStyle = -20;
    public const long WsExToolWindow = 0x00000080L;
    public const long WsExNoActivate = 0x08000000L;
    public static readonly IntPtr HwndTopmost = new(-1);
    public static readonly IntPtr HwndNotTopmost = new(-2);
    public const uint SwpNoSize = 0x0001;
    public const uint SwpNoMove = 0x0002;
    public const uint SwpNoZOrder = 0x0004;
    public const uint SwpNoActivate = 0x0010;

    public const uint EventSystemForeground = 0x0003;
    public const uint EventSystemMinimizeStart = 0x0016;
    public const uint EventSystemMinimizeEnd = 0x0017;
    public const uint EventObjectDestroy = 0x8001;
    public const uint EventObjectHide = 0x8003;
    public const uint EventObjectLocationChange = 0x800B;
    public const uint EventObjectCloaked = 0x8017;
    public const uint EventObjectUncloaked = 0x8018;

    private const uint GwOwner = 4;
    private const uint DwmwaExtendedFrameBounds = 9;
    private const uint DwmwaCloaked = 14;
    private const uint MonitorDefaultToNearest = 2;
    private const uint WinEventOutOfContext = 0;
    private const uint WinEventSkipOwnProcess = 2;
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr p);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref Point p);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int virtualKey);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int n);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int n, IntPtr value);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder className, int capacity);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, uint attribute, out uint value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr h, uint attribute, out Rect value, int size);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventDelegate callback, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref JobExtendedLimits limits, uint size);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    public static SafeFileHandle? TryAttachProbeJob(Process process)
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        var limits = new JobExtendedLimits { Basic = new JobBasicLimits { LimitFlags = JobObjectLimitKillOnJobClose } };
        try
        {
            if (!job.IsInvalid &&
                SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<JobExtendedLimits>()) &&
                AssignProcessToJobObject(job, process.Handle))
                return job;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        job.Dispose();
        return null;
    }

    public static IntPtr HookWindowEvents(uint first, uint last, WinEventDelegate callback, uint pid = 0)
    {
        var flags = WinEventOutOfContext;
        if (pid != 0) flags |= WinEventSkipOwnProcess;
        return SetWinEventHook(first, last, IntPtr.Zero, callback, pid, 0, flags);
    }

    public static IntPtr GetMonitor(IntPtr hwnd) => MonitorFromWindow(hwnd, MonitorDefaultToNearest);

    public static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DwmwaCloaked, out uint cloaked, sizeof(uint)) == 0 && cloaked != 0;

    public static bool TryGetHostGeometry(IntPtr hwnd, out HostGeometry geometry)
    {
        geometry = default;
        var monitor = GetMonitor(hwnd);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return false;

        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out Rect frame, Marshal.SizeOf<Rect>()) != 0 &&
            !GetWindowRect(hwnd, out frame)) return false;
        var dpi = GetDpiForWindow(hwnd);
        if (dpi == 0 || frame.Width <= 0 || frame.Height <= 0) return false;
        geometry = new HostGeometry(frame, info.WorkArea, monitor, dpi / 96.0);
        return true;
    }

    public static bool TryGetScreenClientRect(IntPtr h, out Rect rect)
    {
        rect = default;
        if (!GetClientRect(h, out var client) || client.Width <= 0 || client.Height <= 0) return false;

        var origin = new Point();
        if (!ClientToScreen(h, ref origin)) return false;

        rect = new Rect
        {
            Left = origin.X,
            Top = origin.Y,
            Right = origin.X + client.Width,
            Bottom = origin.Y + client.Height
        };
        return true;
    }

    private static bool IsAntigravityMainWindow(IntPtr h, uint requiredPid)
    {
        if (h == IntPtr.Zero || !IsWindowVisible(h) || GetWindow(h, GwOwner) != IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out var pid);
        if (pid == 0 || (requiredPid != 0 && pid != requiredPid)) return false;

        var className = new StringBuilder(64);
        if (GetClassName(h, className, className.Capacity) == 0 ||
            !string.Equals(className.ToString(), "Chrome_WidgetWin_1", StringComparison.Ordinal)) return false;
        if ((GetWindowLongPtr(h, GwlExStyle).ToInt64() & WsExToolWindow) != 0) return false;
        if (IsCloaked(h)) return false;
        if (requiredPid != 0) return true;

        try
        {
            using var p = Process.GetProcessById((int)pid);
            return string.Equals(p.ProcessName, "Antigravity", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    public static bool IsWindowOrOwnedBy(IntPtr window, IntPtr owner)
    {
        if (owner == IntPtr.Zero) return false;
        for (var h = window; h != IntPtr.Zero; h = GetWindow(h, GwOwner))
        {
            if (h == owner) return true;
        }
        return false;
    }

    public static IntPtr FindHost(IntPtr foreground, IntPtr preferred, uint requiredPid = 0)
    {
        for (var h = foreground; h != IntPtr.Zero; h = GetWindow(h, GwOwner))
        {
            if (IsAntigravityMainWindow(h, requiredPid)) return h;
        }
        if (IsAntigravityMainWindow(preferred, requiredPid)) return preferred;

        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            if (!IsAntigravityMainWindow(h, requiredPid)) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    public static void MakeNonActivatingToolWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        long ex = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(ex | WsExToolWindow | WsExNoActivate));
    }
}
