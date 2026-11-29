using System;
using System.Globalization;
using Machitan.Config;
using Machitan.Core;
using Microsoft.UI.Dispatching;
using Windows.UI.ViewManagement;
using Color = Windows.UI.Color;

namespace Machitan.Visuals;

/// <summary>
/// Machitan's accent colour (spec, Batch 7; reworked in 0.9.3). Automatic is Windows' own
/// accent colour; Custom is a colour the user picks in Settings. Follows Windows' accent
/// changes. <see cref="Changed"/> is raised on the UI thread.
/// </summary>
internal sealed class AccentService : IDisposable
{
    private readonly DispatcherQueue _queue;
    private readonly UISettings _ui = new();
    private AccentSource _source;
    private Color? _custom;
    private string _lastLogged = string.Empty;
    private bool _started;
    private bool _disposed;

    internal AccentService(DispatcherQueue queue)
    {
        _queue = queue;
        _ui.ColorValuesChanged += OnWindowsColours;
        Current = WindowsAccent();
    }

    /// <summary>Raised on the UI thread when <see cref="Current"/> changes.</summary>
    internal event Action? Changed;

    /// <summary>The accent colour now.</summary>
    internal Color Current { get; private set; }

    /// <summary>Starts following Windows' accent colour (UI thread).</summary>
    internal void Start(AccentSource source)
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        _source = source;
        Recompute();
    }

    /// <summary>The setting changed (UI thread).</summary>
    internal void SetSource(AccentSource source)
    {
        if (!_started || _disposed || source == _source)
        {
            return;
        }

        _source = source;
        Recompute();
    }

    /// <summary>The custom colour changed (UI thread): "#RRGGBB", or empty for none.</summary>
    internal void SetCustomColor(string hex)
    {
        if (_disposed)
        {
            return;
        }

        Color? colour = TryParseHex(hex, out Color parsed) ? parsed : null;
        if (colour.Equals(_custom))
        {
            return;
        }

        _custom = colour;
        Recompute();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ui.ColorValuesChanged -= OnWindowsColours;
    }

    private void OnWindowsColours(UISettings sender, object args)
    {
        // Raised on a background thread.
        _queue.TryEnqueue(Recompute);
    }

    private void Recompute()
    {
        if (_disposed)
        {
            return;
        }

        Color colour;
        string origin;
        if (_source == AccentSource.Custom && _custom is Color custom)
        {
            colour = custom;
            origin = "the custom colour, as chosen in Settings";
        }
        else
        {
            colour = WindowsAccent();
            origin = _source == AccentSource.Custom
                ? "Windows' accent colour, as no custom colour is chosen"
                : "Windows' accent colour, as chosen in Settings";
        }

        string line = "Accent colour: #" + colour.R.ToString("X2", CultureInfo.InvariantCulture)
            + colour.G.ToString("X2", CultureInfo.InvariantCulture)
            + colour.B.ToString("X2", CultureInfo.InvariantCulture) + " from " + origin + ".";
        if (!string.Equals(line, _lastLogged, StringComparison.Ordinal))
        {
            _lastLogged = line;
            Log.Info(line);
        }

        if (!colour.Equals(Current))
        {
            Current = colour;
            Changed?.Invoke();
        }
    }

    /// <summary>"#RRGGBB" as a colour, or false.</summary>
    internal static bool TryParseHex(string? hex, out Color colour)
    {
        colour = default;
        string clean = (hex ?? string.Empty).Trim();
        if (clean.Length != 7 || clean[0] != '#')
        {
            return false;
        }

        if (!int.TryParse(clean.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
        {
            return false;
        }

        colour = Microsoft.UI.ColorHelper.FromArgb(255, (byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
        return true;
    }

    private Color WindowsAccent()
    {
        try
        {
            return _ui.GetColorValue(UIColorType.Accent);
        }
        catch (Exception)
        {
            return Microsoft.UI.ColorHelper.FromArgb(255, 76, 194, 255);
        }
    }
}
