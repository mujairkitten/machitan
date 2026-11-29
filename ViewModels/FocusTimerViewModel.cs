using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Machitan.ViewModels;

/// <summary>
/// The Focus timer's state (Widgets batch 2): which phase it is in, how much is left, whether it is running, and how many work sessions are done. The widget calls Tick once a second while it is shown; the ViewModel never builds UI and never touches files or settings. The lengths come in through the constructor (the widget reads them from its own options).
/// </summary>
internal sealed partial class FocusTimerViewModel : ObservableObject
{
    private int _workSeconds;
    private int _breakSeconds;

    /// <summary>"Work" or "Break".</summary>
    [ObservableProperty]
    public partial string Phase { get; set; } = "Work";

    /// <summary>How much of this phase is left.</summary>
    [ObservableProperty]
    public partial TimeSpan Remaining { get; set; } = TimeSpan.FromMinutes(25);

    /// <summary>How much of this phase is done, 0 to 1.</summary>
    [ObservableProperty]
    public partial double Progress { get; set; }

    /// <summary>Work sessions finished.</summary>
    [ObservableProperty]
    public partial int SessionsCompleted { get; set; }

    /// <summary>True while the countdown runs.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    /// <summary>Raised when a phase ends (work done or break done), after the next phase is set up.</summary>
    public event EventHandler? PhaseEnded;

    internal FocusTimerViewModel(int workMinutes, int breakMinutes)
    {
        Configure(workMinutes, breakMinutes);
    }

    /// <summary>The lengths, in minutes (clamped to 1..180); the countdown restarts at the work phase, the sessions done stay.</summary>
    internal void Configure(int workMinutes, int breakMinutes)
    {
        _workSeconds = Math.Clamp(workMinutes, 1, 180) * 60;
        _breakSeconds = Math.Clamp(breakMinutes, 1, 180) * 60;
        IsRunning = false;
        Phase = "Work";
        Remaining = TimeSpan.FromSeconds(_workSeconds);
        Progress = 0;
    }

    [RelayCommand]
    private void Start()
    {
        if (Remaining <= TimeSpan.Zero)
        {
            Remaining = TimeSpan.FromSeconds(Phase == "Break" ? _breakSeconds : _workSeconds);
            Progress = 0;
        }

        IsRunning = true;
    }

    [RelayCommand]
    private void Pause()
    {
        IsRunning = false;
    }

    [RelayCommand]
    private void Reset()
    {
        IsRunning = false;
        Phase = "Work";
        Remaining = TimeSpan.FromSeconds(_workSeconds);
        Progress = 0;
    }

    /// <summary>One second passed (the widget calls this while shown): count down, and change phase at zero.</summary>
    internal void Tick()
    {
        if (!IsRunning)
        {
            return;
        }

        Remaining = Remaining - TimeSpan.FromSeconds(1);
        if (Remaining > TimeSpan.Zero)
        {
            int length = Phase == "Break" ? _breakSeconds : _workSeconds;
            Progress = length > 0 ? 1 - (Remaining.TotalSeconds / length) : 0;
            return;
        }

        // The phase is done: a finished work phase counts, then the other phase waits to be started.
        Remaining = TimeSpan.Zero;
        Progress = 0;
        IsRunning = false;
        if (Phase == "Work")
        {
            SessionsCompleted++;
            Phase = "Break";
            Remaining = TimeSpan.FromSeconds(_breakSeconds);
        }
        else
        {
            Phase = "Work";
            Remaining = TimeSpan.FromSeconds(_workSeconds);
        }

        PhaseEnded?.Invoke(this, EventArgs.Empty);
    }
}
