using System;
using System.Collections.Generic;
using Machitan.Core;
using Machitan.Interop;

namespace Machitan.Shell;

/// <summary>Launch-only display choices. No settings are read or written by the spike.</summary>
internal sealed class ScreenPlacementSpike
{
    private const string Argument = "--multi-monitor-spike";
    private const string Primary = "primary";
    private const string DevicePrefix = @"\\.\";

    private ScreenPlacementSpike(string bar, string dynaland, string corners)
    {
        Bar = new Target("bar", bar);
        Dynaland = new Target("Dynaland", dynaland);
        Corners = new Target("corner indicators", corners);
    }

    internal Target Bar { get; }
    internal Target Dynaland { get; }
    internal Target Corners { get; }

    internal static ScreenPlacementSpike? FromCommandLine()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length < 2 || !args[1].Equals(Argument, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            List<User32.SpikeDisplay> displays = User32.EnumerateSpikeDisplays();
            if (displays.Count == 0)
            {
                Log.Warn("Multi-monitor spike: Windows reported no usable displays.");
            }

            foreach (User32.SpikeDisplay display in displays)
            {
                RECT r = display.Bounds;
                Log.Info($"Multi-monitor spike: {ShortName(display.Name)}{(display.Primary ? " (primary)" : "")} bounds={r.Left},{r.Top} to {r.Right},{r.Bottom}.");
            }

            if (args.Length == 5 && IsChoice(args[2]) && IsChoice(args[3]) && IsChoice(args[4]))
            {
                return new ScreenPlacementSpike(args[2], args[3], args[4]);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Multi-monitor spike: the displays could not be listed.", ex);
        }

        Log.Info("Multi-monitor spike: normal placement. Usage: --multi-monitor-spike <bar> <Dynaland> <corners>; use primary or a DISPLAY number from the log.");
        return null;
    }

    private static bool IsChoice(string value)
    {
        if (value.Equals(Primary, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        const string prefix = "DISPLAY";
        if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || value.Length == prefix.Length)
        {
            return false;
        }

        foreach (char digit in value.AsSpan(prefix.Length))
        {
            if (digit is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static string ShortName(string device)
    {
        return device.StartsWith(DevicePrefix, StringComparison.Ordinal) ? device[DevicePrefix.Length..] : device;
    }

    internal static User32.SpikeDisplay? SelectDisplay(IReadOnlyList<User32.SpikeDisplay> displays, string choice, out bool fallback)
    {
        User32.SpikeDisplay? primary = null;
        foreach (User32.SpikeDisplay display in displays)
        {
            if (ShortName(display.Name).Equals(choice, StringComparison.OrdinalIgnoreCase))
            {
                fallback = false;
                return display;
            }

            if (display.Primary)
            {
                primary = display;
            }
        }

        fallback = !choice.Equals(Primary, StringComparison.OrdinalIgnoreCase);
        return primary;
    }

    internal sealed class Target
    {
        private readonly string _surface;
        private readonly string _choice;
        private string? _lastStatus;

        internal Target(string surface, string choice)
        {
            _surface = surface;
            _choice = choice;
        }

        /// <summary>Put the real HWND on the target before asking Windows for its effective DPI.</summary>
        internal bool TryPrepare(nint hwnd, out User32.SpikeDisplay display, out double scale)
        {
            display = default;
            scale = 1;
            try
            {
                if (SelectDisplay(User32.EnumerateSpikeDisplays(), _choice, out bool fallback) is not User32.SpikeDisplay resolved)
                {
                    Note("no target display available; using normal placement.", warn: true);
                    return false;
                }

                if (User32.MonitorFromWindow(hwnd, 0) != resolved.Handle)
                {
                    // Use an in-bounds temporary rectangle. Keep the current size when it fits.
                    User32.GetWindowRect(hwnd, out RECT current);
                    RECT bounds = resolved.Bounds;
                    int width = Math.Clamp(current.Width, 1, bounds.Width);
                    int height = Math.Clamp(current.Height, 1, bounds.Height);
                    if (!User32.SetWindowPos(hwnd, 0,
                            bounds.Left + ((bounds.Width - width) / 2), bounds.Top + ((bounds.Height - height) / 2),
                            width, height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE)
                        || User32.MonitorFromWindow(hwnd, 0) != resolved.Handle)
                    {
                        Note("could not move the window to its target; using normal placement.", warn: true);
                        return false;
                    }
                }

                uint dpi = User32.GetDpiForWindow(hwnd);
                if (dpi == 0)
                {
                    Note("Windows returned no window DPI; using normal placement.", warn: true);
                    return false;
                }

                display = resolved;
                scale = dpi / 96.0;
                Note($"{(fallback ? "target missing; fallback to primary " : "")}{ShortName(resolved.Name)} at {dpi} DPI.");
                return true;
            }
            catch (Exception)
            {
                Note("display placement failed; using normal placement.", warn: true);
                return false;
            }
        }

        private void Note(string status, bool warn = false)
        {
            if (status == _lastStatus)
            {
                return;
            }

            _lastStatus = status;
            string message = "Multi-monitor spike: " + _surface + " " + status;
            if (warn)
            {
                Log.Warn(message);
            }
            else
            {
                Log.Info(message);
            }
        }
    }
}
