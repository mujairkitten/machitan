using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Machitan.Interop;

/// <summary>winuser.h MONITORINFO (40 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MONITORINFO
{
    public int cbSize;
    public RECT rcMonitor;
    public RECT rcWork;
    public uint dwFlags;
}

/// <summary>user32.dll: which screen a window is on, and the part of it windows may use.</summary>
internal static partial class User32
{
    internal const uint MONITOR_DEFAULTTOPRIMARY = 1;

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromWindow(nint hwnd, uint flags);

    internal const uint MONITOR_DEFAULTTONEAREST = 2;

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromPoint(POINT point, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetMonitorInfo(nint monitor, ref MONITORINFO info);

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct MONITORINFOEXW
    {
        public MONITORINFO Info;
        public fixed char Device[32];
    }

    internal readonly record struct SpikeDisplay(nint Handle, string Name, RECT Bounds, RECT Work, bool Primary);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static partial int GetSpikeMonitorInfo(nint monitor, ref MONITORINFOEXW info);

    internal static unsafe List<SpikeDisplay> EnumerateSpikeDisplays()
    {
        var displays = new List<SpikeDisplay>();
        GCHandle state = GCHandle.Alloc(displays);
        try
        {
            if (!EnumDisplayMonitors(0, 0, &OnSpikeDisplay, GCHandle.ToIntPtr(state)))
            {
                displays.Clear();
            }
        }
        finally
        {
            state.Free();
        }

        return displays;
    }

    [UnmanagedCallersOnly]
    private static unsafe int OnSpikeDisplay(nint monitor, nint dc, RECT* clip, nint state)
    {
        try
        {
            var info = new MONITORINFOEXW();
            info.Info.cbSize = sizeof(MONITORINFOEXW);
            if (GCHandle.FromIntPtr(state).Target is List<SpikeDisplay> displays
                && GetSpikeMonitorInfo(monitor, ref info) != 0
                && info.Info.rcMonitor.Width > 0 && info.Info.rcMonitor.Height > 0)
            {
                var device = new ReadOnlySpan<char>(info.Device, 32);
                int end = device.IndexOf('\0');
                string name = new string(end >= 0 ? device[..end] : device);
                displays.Add(new SpikeDisplay(monitor, name, info.Info.rcMonitor, info.Info.rcWork, (info.Info.dwFlags & 1) != 0));
            }

            return 1;
        }
        catch
        {
            // Do not let a managed exception cross the native callback boundary.
            return 0;
        }
    }

    /// <summary>The whole screen the window is on (or the main screen when the window is 0). Physical pixels.</summary>
    internal static bool TryGetMonitorRect(nint hwnd, out RECT monitorRect)
    {
        monitorRect = default;
        nint monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTOPRIMARY);
        if (monitor == 0)
        {
            return false;
        }

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        monitorRect = info.rcMonitor;
        return true;
    }

    /// <summary>The whole screen a point is on (the nearest screen when it is on none). Physical pixels.</summary>
    internal static bool TryGetMonitorRectAt(POINT point, out RECT monitorRect)
    {
        monitorRect = default;
        nint monitor = MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST);
        if (monitor == 0)
        {
            return false;
        }

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        monitorRect = info.rcMonitor;
        return true;
    }

    /// <summary>
    /// The work area (the screen minus the strips taskbars keep for themselves) of the screen
    /// the window is on, or of the main screen when the window is 0. Physical pixels.
    /// </summary>
    internal static bool TryGetWorkArea(nint hwnd, out RECT workArea)
    {
        workArea = default;
        nint monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTOPRIMARY);
        if (monitor == 0)
        {
            return false;
        }

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        workArea = info.rcWork;
        return true;
    }
}
