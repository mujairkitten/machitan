using System;
using System.Collections.Generic;
using System.IO;
using Machitan.Core;
using Machitan.Interop;

namespace Machitan.Shell;

/// <summary>
/// One app's volume on the default speakers, through Core Audio's audio sessions: a session
/// is found by the process that owns it, and its volume is read and set through
/// ISimpleAudioVolume. Use on the UI thread (COM is started there). A process with no session
/// (nothing playing, or nothing ever played) simply has no volume to show, so the caller
/// hides the control. Nothing here throws: a missing device or session is a false return,
/// not an exception. A process with more than one session (a browser with several sounding
/// tabs) is matched to the first one found; the rest keep their own levels.
/// The calls go through the vtables directly (ComCall, the same path the microphone
/// detection uses), because asking for the owning process through the IAudioSessionControl2
/// interface returned process id 0 for every session; the raw slot returns the real one.
/// </summary>
internal static unsafe class AppAudio
{
    private static readonly Guid ClsidDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid IidSessionManager2 = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
    private static readonly Guid IidSessionControl2 = new("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d");
    private static readonly Guid IidSimpleAudioVolume = new("87CE5498-68D6-44E5-9215-6DA47EF883D8");

    private const int SessionStateActive = 1;

    private static string _lastProblem = string.Empty;
    private static readonly HashSet<uint> s_diagnosed = new();

    /// <summary>Level 0..1 and mute for the process's session. False when it has no session.</summary>
    internal static bool TryGetVolume(uint processId, out float level, out bool muted)
    {
        level = 0;
        muted = false;
        nint volume = FindVolume(processId);
        if (volume == 0)
        {
            return false;
        }

        try
        {
            float foundLevel = 0;
            int mute = 0;
            // ISimpleAudioVolume::GetMasterVolume (slot 4), GetMute (slot 6).
            int hr = ((delegate* unmanaged<nint, float*, int>)ComCall.Slot(volume, 4))(volume, &foundLevel);
            if (hr != 0)
            {
                return false;
            }

            hr = ((delegate* unmanaged<nint, int*, int>)ComCall.Slot(volume, 6))(volume, &mute);
            if (hr != 0)
            {
                return false;
            }

            level = foundLevel;
            muted = mute != 0;
            return true;
        }
        finally
        {
            ComCall.Release(volume);
        }
    }

    /// <summary>
    /// Sets the process's volume (0..1) and clears its mute, so dragging the slider is heard
    /// even when the app was muted.
    /// </summary>
    internal static void SetVolume(uint processId, float level)
    {
        nint volume = FindVolume(processId);
        if (volume == 0)
        {
            return;
        }

        try
        {
            level = Math.Clamp(level, 0f, 1f);
            // ISimpleAudioVolume::SetMasterVolume (slot 3), SetMute (slot 5). No event context.
            int hr = ((delegate* unmanaged<nint, float, Guid*, int>)ComCall.Slot(volume, 3))(volume, level, (Guid*)0);
            if (hr != 0)
            {
                Note("App volume: Windows did not take the new level (0x" + hr.ToString("X8") + ").");
                return;
            }

            int mute = 0;
            if (((delegate* unmanaged<nint, int*, int>)ComCall.Slot(volume, 6))(volume, &mute) == 0 && mute != 0)
            {
                hr = ((delegate* unmanaged<nint, int, Guid*, int>)ComCall.Slot(volume, 5))(volume, 0, (Guid*)0);
                if (hr != 0)
                {
                    Note("App volume: Windows did not clear the mute (0x" + hr.ToString("X8") + ").");
                }
            }
        }
        finally
        {
            ComCall.Release(volume);
        }
    }

    /// <summary>Sets the process's mute without changing its level.</summary>
    internal static void SetMute(uint processId, bool mute)
    {
        nint volume = FindVolume(processId);
        if (volume == 0)
        {
            return;
        }

        try
        {
            // ISimpleAudioVolume::SetMute (slot 5). No event context.
            int hr = ((delegate* unmanaged<nint, int, Guid*, int>)ComCall.Slot(volume, 5))(volume, mute ? 1 : 0, (Guid*)0);
            if (hr != 0)
            {
                Note("App volume: Windows did not take the mute (0x" + hr.ToString("X8") + ").");
            }
        }
        finally
        {
            ComCall.Release(volume);
        }
    }

    /// <summary>
    /// The session's volume control for this process, as a raw ISimpleAudioVolume pointer, or
    /// 0 when it has no session. The caller releases the returned pointer. Every other COM
    /// object is released here.
    /// </summary>
    private static nint FindVolume(uint processId)
    {
        nint enumerator = 0;
        nint device = 0;
        nint manager = 0;
        nint sessions = 0;
        try
        {
            Guid classId = ClsidDeviceEnumerator;
            Guid interfaceId = IidDeviceEnumerator;
            if (Ole32.CoCreateInstance(&classId, 0, CoreAudio.ClsctxAll, &interfaceId, &enumerator) < 0 || enumerator == 0)
            {
                return 0;
            }

            // IMMDeviceEnumerator::GetDefaultAudioEndpoint (slot 4), render, console role.
            if (((delegate* unmanaged<nint, int, int, nint*, int>)ComCall.Slot(enumerator, 4))(enumerator, CoreAudio.RenderFlow, CoreAudio.ConsoleRole, &device) < 0 || device == 0)
            {
                return 0;
            }

            // IMMDevice::Activate (slot 3), IID_IAudioSessionManager2.
            Guid managerId = IidSessionManager2;
            if (((delegate* unmanaged<nint, Guid*, uint, nint, nint*, int>)ComCall.Slot(device, 3))(device, &managerId, CoreAudio.ClsctxAll, 0, &manager) < 0 || manager == 0)
            {
                return 0;
            }

            // IAudioSessionManager2::GetSessionEnumerator (slot 5).
            if (((delegate* unmanaged<nint, nint*, int>)ComCall.Slot(manager, 5))(manager, &sessions) < 0 || sessions == 0)
            {
                return 0;
            }

            int count = 0;
            if (((delegate* unmanaged<nint, int*, int>)ComCall.Slot(sessions, 3))(sessions, &count) < 0 || count <= 0)
            {
                return 0;
            }

            // The window's process and the session's process are not always the same one:
            // a browser plays sound from a separate audio-service process, so match the
            // executable too, not just the process id.
            string? targetPath = WindowInfo.GetProcessIdentity(processId).Path;
            var seen = new List<string>();
            for (int i = 0; i < count; i++)
            {
                nint control = 0;
                nint control2 = 0;
                try
                {
                    // IAudioSessionEnumerator::GetSession (slot 4).
                    if (((delegate* unmanaged<nint, int, nint*, int>)ComCall.Slot(sessions, 4))(sessions, i, &control) < 0 || control == 0)
                    {
                        continue;
                    }

                    // IAudioSessionControl::GetState (slot 3): 0 inactive, 1 active, 2 expired.
                    int state = 0;
                    ((delegate* unmanaged<nint, int*, int>)ComCall.Slot(control, 3))(control, &state);

                    Guid control2Id = IidSessionControl2;
                    if (ComCall.Query(control, &control2Id, &control2) < 0 || control2 == 0)
                    {
                        continue;
                    }

                    // IAudioSessionControl2::GetProcessId (slot 14).
                    uint pid = 0;
                    if (((delegate* unmanaged<nint, uint*, int>)ComCall.Slot(control2, 14))(control2, &pid) < 0)
                    {
                        continue;
                    }

                    string? sessionPath = pid == 0 ? null : WindowInfo.GetProcessIdentity(pid).Path;
                    seen.Add(pid + " (" + FileName(sessionPath) + ", " + StateWord(state) + ")");
                    if (pid == 0)
                    {
                        continue;
                    }

                    bool sameProcess = pid == processId;
                    bool sameApp = targetPath is not null && sessionPath is not null
                        && string.Equals(targetPath, sessionPath, StringComparison.OrdinalIgnoreCase);
                    if (!sameProcess && !sameApp)
                    {
                        continue;
                    }

                    // The session's volume control, by its own interface id.
                    Guid volumeId = IidSimpleAudioVolume;
                    nint volume = 0;
                    if (ComCall.Query(control, &volumeId, &volume) < 0 || volume == 0)
                    {
                        continue;
                    }

                    return volume;
                }
                finally
                {
                    ComCall.Release(control2);
                    ComCall.Release(control);
                }
            }

            Diagnose(processId, targetPath, count, seen);
            return 0;
        }
        finally
        {
            ComCall.Release(sessions);
            ComCall.Release(manager);
            ComCall.Release(device);
            ComCall.Release(enumerator);
        }
    }

    /// <summary>AudioSessionState as a word, for the log.</summary>
    private static string StateWord(int state)
    {
        return state switch
        {
            0 => "Inactive",
            1 => "Active",
            2 => "Expired",
            _ => "state " + state,
        };
    }

    /// <summary>
    /// One line in diagnostics.log when sessions exist but none matched, so the miss can be
    /// seen: the process asked about, and every session on the default device. Once per
    /// process, so hovering around does not fill the log.
    /// </summary>
    private static void Diagnose(uint processId, string? targetPath, int count, List<string> seen)
    {
        if (!s_diagnosed.Add(processId))
        {
            return;
        }

        Log.Warn("App volume: no session matched process " + processId + " (" + FileName(targetPath) + "); "
            + count + " sessions on the default device: " + string.Join(", ", seen) + ".");
    }

    /// <summary>The file name of an executable path, for the log (never a full path).</summary>
    private static string FileName(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "?";
        }

        try
        {
            return Path.GetFileName(path);
        }
        catch (Exception)
        {
            return "?";
        }
    }

    /// <summary>Logs a problem once, not on every lookup.</summary>
    private static void Note(string problem)
    {
        if (problem == _lastProblem)
        {
            return;
        }

        _lastProblem = problem;
        Log.Warn(problem);
    }
}
