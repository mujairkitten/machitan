using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Machitan.Core;
using Machitan.Interop;

namespace Machitan.Shell;

/// <summary>
/// Hides Explorer's own taskbar while Machitan runs and puts it back afterwards.
///
/// Hiding the window alone would leave Explorer's strip of the screen reserved, so the
/// taskbar is first switched to auto-hide (which frees the space) and then hidden.
/// Machitan has a hidden "Shell_TrayWnd" window of its own (the tray receiver, see
/// TrayIconService), so Explorer's is found with <see cref="FindExplorerTray"/>, never by
/// class name alone.
/// The state it had before is kept in a small file, so that any process can restore it:
/// the shell on a clean exit, or the guardian after a crash.
/// Nothing here throws.
/// </summary>
internal static class ExplorerTaskbar
{
    private const string PrimaryClass = "Shell_TrayWnd";
    private const string SecondaryClass = "Shell_SecondaryTrayWnd";
    private static bool s_haveMemoryState;
    private static uint s_memoryState;

    /// <summary>
    /// Explorer's main taskbar window: a "Shell_TrayWnd" window of another process, the one
    /// holding the tray area (TrayNotifyWnd) when there is a choice; 0 when there is none.
    /// </summary>
    internal static nint FindExplorerTray()
    {
        uint self = (uint)Environment.ProcessId;
        nint fallback = 0;
        nint window = 0;
        for (int guard = 0; guard < 16; guard++)
        {
            window = User32.FindWindowEx(0, window, PrimaryClass, null);
            if (window == 0)
            {
                break;
            }

            User32.GetWindowThreadProcessId(window, out uint owner);
            if (owner == self || !IsExplorer(owner))
            {
                continue;
            }

            if (User32.FindWindowEx(window, 0, "TrayNotifyWnd", null) != 0)
            {
                return window;
            }

            if (fallback == 0)
            {
                fallback = window;
            }
        }

        return fallback;
    }

    /// <summary>True when the process is explorer.exe; class name alone can be faked by any app.</summary>
    private static bool IsExplorer(uint processId)
    {
        string? path = processId == 0 ? null : WindowInfo.GetProcessPath(processId);
        return path is not null
            && string.Equals(Path.GetFileName(path), "explorer.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Switches the taskbar to auto-hide and hides it.</summary>
    internal static void Hide()
    {
        // Without a guardian nothing would put the taskbar back after a crash, so it stays visible.
        if (!Guardian.Running)
        {
            Log.Warn("Explorer's taskbar stays visible: the guardian is not running.");
            return;
        }

        try
        {
            nint tray = FindExplorerTray();
            if (tray == 0)
            {
                Log.Warn("Explorer's taskbar was not found; nothing to hide.");
                return;
            }

            uint current = GetState(tray);
            bool recorded = SaveOriginalStateOnceOrWarn(current);

            // Auto-hide is only set when the original state is on record: without a
            // record, a crash would leave Explorer's taskbar auto-hiding for good (the
            // guardian is another process and has no memory of it). The windows are
            // still hidden either way.
            if (recorded && (current & Shell32.ABS_AUTOHIDE) == 0)
            {
                SetState(tray, current | Shell32.ABS_AUTOHIDE);
            }
            else if (!recorded)
            {
                Log.Warn("Explorer's taskbar windows are hidden without auto-hide: its original state could not be recorded.");
            }

            int hidden = HideVisibleWindows();
            Log.Info("Explorer's taskbar set to auto-hide and hidden ("
                + hidden.ToString(CultureInfo.InvariantCulture)
                + " window(s) were showing at that moment; any that reappear are hidden again within a quarter second).");
        }
        catch (Exception ex)
        {
            Log.Error("Explorer's taskbar could not be hidden.", ex);
        }
    }

    /// <summary>
    /// Explorer shows its taskbar again on its own now and then (and after an Explorer
    /// restart). Called from a timer to hide it again. Cheap when nothing is visible.
    /// </summary>
    internal static void EnsureHidden()
    {
        // Called several times a second: nothing is hidden again without a guardian (see Hide).
        if (!Guardian.Running)
        {
            return;
        }

        try
        {
            HideVisibleWindows();
        }
        catch (Exception)
        {
            // Called several times a second; a failure here is not worth a log line each time.
        }
    }

    /// <summary>Puts the taskbar back the way it was. Safe to call more than once.</summary>
    internal static void Restore()
    {
        try
        {
            nint tray = FindExplorerTray();

            if (tray != 0)
            {
                if (TryReadOriginalState(out uint original))
                {
                    SetState(tray, original);
                    DeleteStateFile();
                }
                else if (File.Exists(AppPaths.TaskbarStateFile))
                {
                    // The record cannot be read: keep it. Deleting it would throw away
                    // the only copy of the original state; a later run (or the user)
                    // can still recover or remove it.
                    Log.Warn("Explorer's taskbar state record could not be read; it is kept, and auto-hide was not changed.");
                }
            }

            foreach (nint window in FindTaskbarWindows())
            {
                if (window == tray)
                {
                    // r24 kept the taskbar shown with an empty window region; remove any such
                    // region left behind (Explorer's taskbar has none of its own).
                    User32.SetWindowRgn(window, 0, true);
                }

                User32.ShowWindow(window, User32.SW_SHOWNA);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Explorer's taskbar could not be restored.", ex);
        }
    }

    private static int HideVisibleWindows()
    {
        int hidden = 0;
        foreach (nint window in FindTaskbarWindows())
        {
            if (User32.IsWindowVisible(window))
            {
                User32.ShowWindow(window, User32.SW_HIDE);
                hidden++;
            }
        }

        return hidden;
    }

    private static List<nint> FindTaskbarWindows()
    {
        var windows = new List<nint>(4);

        nint primary = FindExplorerTray();
        if (primary != 0)
        {
            windows.Add(primary);
        }

        // One secondary taskbar per extra monitor.
        nint secondary = 0;
        for (int guard = 0; guard < 16; guard++)
        {
            secondary = User32.FindWindowEx(0, secondary, SecondaryClass, null);
            if (secondary == 0)
            {
                break;
            }

            User32.GetWindowThreadProcessId(secondary, out uint owner);
            if (IsExplorer(owner))
            {
                windows.Add(secondary);
            }
        }

        return windows;
    }

    private static uint GetState(nint tray)
    {
        APPBARDATA data = NewData(tray);
        return (uint)Shell32.SHAppBarMessage(Shell32.ABM_GETSTATE, ref data);
    }

    private static void SetState(nint tray, uint state)
    {
        APPBARDATA data = NewData(tray);
        data.lParam = (nint)state;
        Shell32.SHAppBarMessage(Shell32.ABM_SETSTATE, ref data);
    }

    private static APPBARDATA NewData(nint tray)
    {
        return new APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
            hWnd = tray,
        };
    }

    /// <summary>
    /// If the file is already there, an earlier run ended without restoring. The state on
    /// file is then the real original, and the current state is our own change: keep the file.
    /// </summary>
    /// <summary>True when the original state is on record (file), so auto-hide may be set.</summary>
    private static bool SaveOriginalStateOnceOrWarn(uint state)
    {
        if (File.Exists(AppPaths.TaskbarStateFile))
        {
            if (TryReadOriginalState(out uint saved))
            {
                s_memoryState = saved;
                s_haveMemoryState = true;
                Log.Info("Explorer's taskbar state from an earlier run is still on file; keeping it.");
                return true;
            }

            Log.Warn("Explorer's taskbar state record from an earlier run could not be read; keeping the file as it is.");
            return false;
        }

        s_memoryState = state;
        s_haveMemoryState = true;
        try
        {
            AppPaths.EnsureDataFolder();
            AtomicFile.WriteAllText(AppPaths.TaskbarStateFile, state.ToString(CultureInfo.InvariantCulture));
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Explorer's taskbar state could not be saved; it is restored in memory for this run only.", ex);
            return false;
        }
    }

    private static bool TryReadOriginalState(out uint state)
    {
        state = 0;
        if (!File.Exists(AppPaths.TaskbarStateFile))
        {
            if (s_haveMemoryState)
            {
                state = s_memoryState;
                return true;
            }

            return false;
        }

        string text = File.ReadAllText(AppPaths.TaskbarStateFile).Trim();

        // Only the two appbar state bits (auto-hide, always-on-top) are a real record.
        if (uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out state)
            && state <= 3)
        {
            return true;
        }

        state = 0;

        if (s_haveMemoryState)
        {
            state = s_memoryState;
            return true;
        }

        return false;
    }

    private static void DeleteStateFile()
    {
        s_haveMemoryState = false;
        s_memoryState = 0;
        if (File.Exists(AppPaths.TaskbarStateFile))
        {
            File.Delete(AppPaths.TaskbarStateFile);
        }
    }
}
