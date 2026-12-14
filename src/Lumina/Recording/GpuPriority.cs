using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Lumina.Services;

namespace Lumina.Recording;

/// <summary>
/// GPU scheduling priority for recording. Windows favors the focused app's GPU work, so while a game keeps the GPU
/// busy, Lumina's frame copies and FFmpeg's encoder can wait behind it for whole frames: the recording stutters
/// even though nothing is short of time. Raising both processes' GPU priority while recording (as other screen
/// recorders do) gets their small amount of work in between the game's frames. Best effort: if Windows refuses,
/// recording carries on as before. Lumina's own windows that show over the game while recording (the countdown, the
/// frame and the controls) are drawn on the GPU and copied back for every frame too, so they hold it as well.
/// </summary>
internal static class GpuPriority
{
    // D3DKMT_SCHEDULINGPRIORITYCLASS. High alone barely helps against a focused game; Realtime does, and Windows
    // allows it without admin rights. The work it covers is a frame copy and the encoder, so the game hardly notices.
    private const int Normal = 2, Realtime = 5;

    /// <summary>This process (GetCurrentProcess's pseudo-handle, which needs no closing).</summary>
    public static IntPtr Self => new(-1);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr process, int priority);

    private static readonly object Gate = new();
    private static int _holders;

    /// <summary>
    /// Raises Lumina's GPU priority until the returned handle is disposed. Holders overlap (the countdown hands over
    /// to the recording, which hands over to the controls fading out); it's restored when the last one lets go.
    /// </summary>
    public static IDisposable Hold()
    {
        lock (Gate)
        {
            if (_holders++ == 0)
            {
                int status = TrySet(Self, Realtime);
                if (status != 0) Log.Info($"GPU priority for Lumina not raised (0x{status:X8})");
            }
        }
        return new Holder();
    }

    private sealed class Holder : IDisposable
    {
        private bool _released;

        public void Dispose()
        {
            lock (Gate)
            {
                if (_released) return;
                _released = true;
                if (--_holders > 0) return;
                TrySet(Self, Normal);
                if (PerfTrace.Enabled && D3DKMTGetProcessSchedulingPriorityClass(Self, out int now) == 0)
                    Log.Info($"perf GPU priority restored to class {now}");
            }
        }
    }

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTGetProcessSchedulingPriorityClass(IntPtr process, out int priority);

    /// <summary>
    /// Raises a child process's GPU priority once it has started using the GPU: Windows refuses the change for a
    /// process that hasn't yet (FFmpeg opens its encoder when the first frame arrives).
    /// </summary>
    public static async Task RaiseWhenReadyAsync(Process process, string who)
    {
        int status = 0;
        for (int attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                if (process.HasExited) return;
                status = TrySet(process.Handle, Realtime);
            }
            catch (InvalidOperationException)
            {
                return; // gone
            }
            if (status == 0)
            {
                Log.Info($"GPU priority for {who} raised after {attempt * 100} ms");
                return;
            }
            await Task.Delay(100);
        }
        Log.Info($"GPU priority for {who} not raised (0x{status:X8})");
    }

    private static int TrySet(IntPtr process, int priority)
    {
        try
        {
            return D3DKMTSetProcessSchedulingPriorityClass(process, priority);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "GPU priority");
            return -1;
        }
    }
}
