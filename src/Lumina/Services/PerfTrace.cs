using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Media;

namespace Lumina.Services;

/// <summary>
/// Opt-in timing for the capture overlay, for checking performance work. Set LUMINA_PERF=1 before starting
/// Lumina and each capture logs how long opening took, phase by phase, and how evenly frames came while the
/// overlay was up. Does nothing otherwise.
/// </summary>
internal static class PerfTrace
{
    public static readonly bool Enabled = Environment.GetEnvironmentVariable("LUMINA_PERF") == "1";

    private static Stopwatch? _clock;
    private static readonly List<string> Marks = new();
    private static readonly List<double> Frames = new();
    private static TimeSpan _lastFrame;
    private static bool _watching;

    /// <summary>Starts timing a capture, from the moment it was asked for.</summary>
    public static void Begin()
    {
        if (!Enabled) return;
        _clock = Stopwatch.StartNew();
        Marks.Clear();
    }

    /// <summary>Notes how long the capture has been running at this step.</summary>
    public static void Mark(string what)
    {
        if (_clock != null) Marks.Add($"{what} {_clock.Elapsed.TotalMilliseconds:0.0}");
    }

    /// <summary>Notes the first frame the overlay drew, logs the opening phases and starts timing frames.</summary>
    public static void FirstFrame()
    {
        if (_clock == null || _watching) return;
        Mark("first frame");
        Log.Info("perf open: " + string.Join(", ", Marks));
        WatchFrames("overlay");
    }

    /// <summary>Stops timing the overlay's frames and logs how they went.</summary>
    public static void End()
    {
        StopFrames();
        _clock = null;
    }

    private static string _framesLabel = "";
    private static long _cpuAtStart;

    /// <summary>Starts timing how evenly WPF draws frames (and how much CPU Lumina uses meanwhile).</summary>
    /// <param name="frames">Also time frames. Watching frames makes WPF draw every frame, so leave it off when
    /// measuring CPU use of something that animates on its own.</param>
    public static void WatchFrames(string label, bool frames = true)
    {
        if (!Enabled || _watching) return;
        _framesLabel = label;
        NameThread("ui");
        Frames.Clear();
        _lastFrame = TimeSpan.Zero;
        _cpuAtStart = Process.GetCurrentProcess().TotalProcessorTime.Ticks;
        _threadsAtStart = ThreadTimes();
        _cpuWatch = Stopwatch.StartNew();
        _watching = true;
        _frameHook = frames;
        if (frames) CompositionTarget.Rendering += OnRendering;
    }

    private static bool _frameHook;
    private static Dictionary<int, double> _threadsAtStart = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> ThreadNames = new();

    /// <summary>Names the calling thread in the per-thread CPU report.</summary>
    public static void NameThread(string name)
    {
        if (Enabled) ThreadNames[GetCurrentThreadId()] = name;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern int GetCurrentThreadId();

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern IntPtr OpenThread(int access, bool inherit, int id);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [System.Runtime.InteropServices.DllImport("ntdll.dll")]
    private static extern int NtQueryInformationThread(IntPtr thread, int infoClass, out IntPtr info, int size, IntPtr returned);

    /// <summary>The module an unnamed thread started in (e.g. a GPU driver), for the per-thread report.</summary>
    private static string Describe(int id)
    {
        if (ThreadNames.TryGetValue(id, out var name)) return name;
        IntPtr h = OpenThread(0x0040 /* QUERY_INFORMATION */, false, id);
        if (h == IntPtr.Zero) return id.ToString();
        try
        {
            if (NtQueryInformationThread(h, 9 /* ThreadQuerySetWin32StartAddress */, out var start, IntPtr.Size, IntPtr.Zero) != 0) return id.ToString();
            foreach (ProcessModule m in Process.GetCurrentProcess().Modules)
            {
                long a = (long)m.BaseAddress, s = (long)start;
                if (s >= a && s < a + m.ModuleMemorySize) return $"{id}:{m.ModuleName}";
            }
            return $"{id}:?";
        }
        finally
        {
            CloseHandle(h);
        }
    }

    private static Dictionary<int, double> ThreadTimes()
    {
        var times = new Dictionary<int, double>();
        foreach (ProcessThread t in Process.GetCurrentProcess().Threads)
        {
            try { times[t.Id] = t.TotalProcessorTime.TotalMilliseconds; } catch { /* exited */ }
        }
        return times;
    }
    private static Stopwatch _cpuWatch = new();

    public static void StopFrames()
    {
        if (!_watching) return;
        _watching = false;
        if (_frameHook) CompositionTarget.Rendering -= OnRendering;
        if (!_frameHook)
        {
            double used = TimeSpan.FromTicks(Process.GetCurrentProcess().TotalProcessorTime.Ticks - _cpuAtStart).TotalMilliseconds;
            Log.Info($"perf cpu ({_framesLabel}): Lumina CPU {used / _cpuWatch.Elapsed.TotalMilliseconds * 100:0}% of a core over {_cpuWatch.Elapsed.TotalSeconds:0.0} s");
            var top = ThreadTimes()
                .Select(t => (t.Key, Ms: t.Value - _threadsAtStart.GetValueOrDefault(t.Key)))
                .OrderByDescending(t => t.Ms).Take(6)
                .Select(t => $"{Describe(t.Key)} {t.Ms / _cpuWatch.Elapsed.TotalMilliseconds * 100:0}%");
            Log.Info($"perf cpu by thread: {string.Join(", ", top)}");
        }
        else if (Frames.Count > 2)
        {
            var sorted = Frames.OrderBy(f => f).ToList();
            double P(double q) => sorted[Math.Min(sorted.Count - 1, (int)(q * sorted.Count))];
            double cpu = TimeSpan.FromTicks(Process.GetCurrentProcess().TotalProcessorTime.Ticks - _cpuAtStart).TotalMilliseconds;
            Log.Info($"perf frames ({_framesLabel}): {Frames.Count} frames in {_cpuWatch.Elapsed.TotalSeconds:0.0} s, median {P(0.5):0.0} ms, " +
                     $"p95 {P(0.95):0.0} ms, max {sorted[^1]:0.0} ms, over 34 ms: {Frames.Count(f => f > 34)}, " +
                     $"Lumina CPU {cpu / _cpuWatch.Elapsed.TotalMilliseconds * 100:0}% of a core, managed heap {GC.GetTotalMemory(false) / 1048576} MB");
        }
    }

    /// <summary>Collects durations for one stage of recording and logs their spread.</summary>
    public sealed class Timings(string name)
    {
        private readonly List<double> _ms = new();
        private long _start;

        public void Start() => _start = Stopwatch.GetTimestamp();

        public void Stop()
        {
            if (!Enabled || _start == 0) return;
            lock (_ms) _ms.Add(Stopwatch.GetElapsedTime(_start).TotalMilliseconds);
            _start = 0;
        }

        public void Report()
        {
            List<double> sorted;
            lock (_ms) sorted = _ms.OrderBy(m => m).ToList();
            if (!Enabled || sorted.Count == 0) return;
            double P(double q) => sorted[Math.Min(sorted.Count - 1, (int)(q * sorted.Count))];
            Log.Info($"perf rec {name}: n {sorted.Count}, median {P(0.5):0.00} ms, p95 {P(0.95):0.00}, p99 {P(0.99):0.00}, max {sorted[^1]:0.0}, total {sorted.Sum() / 1000:0.0} s");
        }
    }

    private static Stopwatch? _commit;

    /// <summary>The user picked the area: times how long until the file is saved and on the clipboard.</summary>
    public static void Commit()
    {
        if (Enabled) _commit = Stopwatch.StartNew();
    }

    public static void Step(string what)
    {
        if (_commit != null) Log.Info($"perf commit: {what} {_commit.Elapsed.TotalMilliseconds:0} ms after release");
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now == _lastFrame) return; // raised more than once for the same frame
        if (_lastFrame != TimeSpan.Zero) Frames.Add((now - _lastFrame).TotalMilliseconds);
        _lastFrame = now;
    }
}
