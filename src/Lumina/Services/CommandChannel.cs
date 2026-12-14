using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using Lumina.Capture;
using Lumina.Native;
using Microsoft.Win32.SafeHandles;

namespace Lumina.Services;

/// <summary>
/// Lets scripts drive the running Lumina from the command line, e.g.
/// <c>Lumina.exe --record --window "Notepad" --seconds 5 --no-editor</c> or
/// <c>Lumina.exe --screenshot --screen 2 --no-editor</c>. A second Lumina.exe forwards its arguments over a
/// named pipe that only the current user can open from this machine, waits for the running instance to
/// answer, prints the saved file's path and exits.
/// </summary>
public static class CommandChannel
{
    /// <summary>Pipe names are machine-wide, so the session id keeps each signed-in session's Lumina apart.</summary>
    private static string PipeName => $"Lumina.Command.{Process.GetCurrentProcess().SessionId}";

    /// <summary>Where the last recording made from the command line is noted, for callers that can't read stdout.</summary>
    public static string LastRecordingFile => Path.Combine(AppPaths.DataDir, "last-recording.txt");

    /// <summary>Where the last screenshot taken from the command line is noted.</summary>
    public static string LastScreenshotFile => Path.Combine(AppPaths.DataDir, "last-screenshot.txt");

    public static bool IsCommand(string[] args) => args.Any(a => a is "--record" or "--stop" or "--screenshot" or "--list");

    // ---- Running instance ---------------------------------------------------------------------------

    /// <summary>Starts listening for commands; each one runs on the UI thread through <paramref name="handler"/>.</summary>
    public static void StartServer(Func<string[], Task<string>> handler)
    {
        _ = Task.Run(() => ListenAsync(handler));
    }

    private static async Task ListenAsync(Func<string[], Task<string>> handler)
    {
        while (true)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = CreatePipe();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Command pipe");
                return; // another Lumina already owns it
            }
            try
            {
                await pipe.WaitForConnectionAsync();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Command pipe connection");
                pipe.Dispose();
                await Task.Delay(1000);
                continue;
            }
            _ = Task.Run(() => ServeAsync(pipe, handler));
        }
    }

    private static NamedPipeServerStream CreatePipe()
    {
        // Only this user, and never over the network.
        var security = new PipeSecurity();
        var user = WindowsIdentity.GetCurrent().User!;
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        return NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    private static async Task ServeAsync(NamedPipeServerStream pipe, Func<string[], Task<string>> handler)
    {
        using (pipe)
        {
            Reply reply;
            try
            {
                var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 1024, leaveOpen: true);
                string line = await reader.ReadLineAsync() ?? "";
                var args = JsonSerializer.Deserialize<string[]>(line) ?? Array.Empty<string>();
                Log.Info("Command: " + string.Join(" ", args));
                string path = await Application.Current.Dispatcher.InvokeAsync(() => handler(args)).Task.Unwrap();
                try
                {
                    string note = args.Contains("--screenshot") ? LastScreenshotFile : LastRecordingFile;
                    File.WriteAllText(note, path + Environment.NewLine, new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Note last capture");
                }
                reply = new Reply(true, path, null);
            }
            catch (Exception ex)
            {
                if (ex is not CommandException) Log.Error(ex, "Command");
                reply = new Reply(false, null, ex.Message);
            }
            try
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(reply) + "\n");
                await pipe.WriteAsync(bytes);
                await pipe.FlushAsync();
            }
            catch (IOException)
            {
                // The caller gave up waiting; the capture is saved either way.
            }
        }
    }

    private sealed record Reply(bool Ok, string? Path, string? Error);

    // ---- Command line client ------------------------------------------------------------------------

    /// <summary>
    /// Sends the command to the running Lumina (starting one in the background first when
    /// <paramref name="startIfNeeded"/>), waits for the answer and prints it. Returns the exit code.
    /// </summary>
    public static int RunClient(string[] args, bool startIfNeeded)
    {
        var output = new ConsoleOutput();
        try
        {
            if (args.Contains("--list"))
            {
                if (args.Length > 1) return output.Fail("--list doesn't take other options.", 1);
                output.Out(ListTargets());
                return 0;
            }
            // The running Lumina has its own working folder, so relative paths are resolved here.
            if (Array.IndexOf(args, "--out") is int o and >= 0 && o + 1 < args.Length && args[o + 1].Length > 0)
            {
                args = (string[])args.Clone();
                args[o + 1] = Path.GetFullPath(args[o + 1]);
            }

            if (startIfNeeded)
            {
                if (args.Contains("--stop")) return output.Fail("Lumina isn't running, so there is no recording to stop.", 2);
                Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--background") { UseShellExecute = false });
            }

            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            try
            {
                pipe.Connect(startIfNeeded ? 30_000 : 10_000);
            }
            catch (TimeoutException)
            {
                return output.Fail(startIfNeeded
                    ? "Lumina didn't start in time."
                    : "The running Lumina doesn't accept commands (it may be an older version). Quit it and try again.", 2);
            }

            byte[] request = new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(args) + "\n");
            pipe.Write(request);
            pipe.Flush();

            using var reader = new StreamReader(pipe, new UTF8Encoding(false));
            string? line = reader.ReadLine();
            var reply = line == null ? null : JsonSerializer.Deserialize<Reply>(line);
            if (reply == null) return output.Fail("Lumina closed before it answered.", 1);
            if (!reply.Ok) return output.Fail(reply.Error ?? "The command failed.", 1);
            output.Out(reply.Path!);
            return 0;
        }
        catch (Exception ex)
        {
            return output.Fail(ex.Message, 1);
        }
    }

    /// <summary>
    /// The screens and windows a command can target, one per line with tab-separated fields:
    /// <c>screen, n, x,y,w,h[, primary]</c>, then <c>screen, all, x,y,w,h</c>, then
    /// <c>window, x,y,w,h or minimized, process, title</c> for each titled window, front to back.
    /// </summary>
    private static string ListTargets()
    {
        static string Rect(Int32Rect r) => FormattableString.Invariant($"{r.X},{r.Y},{r.Width},{r.Height}");

        var lines = new List<string>();
        var monitors = CaptureCommand.OrderScreens(MonitorInfo.GetAll());
        for (int i = 0; i < monitors.Count; i++)
            lines.Add($"screen\t{i + 1}\t{Rect(monitors[i].Bounds)}{(monitors[i].IsPrimary ? "\tprimary" : "")}");
        lines.Add($"screen\tall\t{Rect(ScreenCapture.VirtualScreen)}");

        // Leave out the running Lumina too: it never targets its own windows.
        string self = Process.GetCurrentProcess().ProcessName;
        foreach (var w in WindowFinder.GetTitledWindows())
        {
            string process = w.ProcessName ?? "";
            if (string.Equals(process, self, StringComparison.OrdinalIgnoreCase)) continue;
            string title = w.Title.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
            lines.Add($"window\t{(w.IsMinimized ? "minimized" : Rect(w.Bounds))}\t{process}\t{title}");
        }
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Stdout and stderr for a GUI app: the caller's redirected handles when it captures output (PowerShell
    /// assignments, pipes, bash), otherwise the console of the shell that started us, if any.
    /// </summary>
    private sealed class ConsoleOutput
    {
        private bool _attached;

        public void Out(string text) => Write(NativeMethods.STD_OUTPUT_HANDLE, text);

        public int Fail(string message, int code)
        {
            Write(NativeMethods.STD_ERROR_HANDLE, "Lumina: " + message);
            return code;
        }

        private void Write(int which, string text)
        {
            try
            {
                IntPtr handle = NativeMethods.GetStdHandle(which);
                if (handle == IntPtr.Zero || handle == new IntPtr(-1) || NativeMethods.GetFileType(handle) == NativeMethods.FILE_TYPE_UNKNOWN)
                {
                    if (!_attached) _attached = NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS);
                    if (!_attached) return;
                    handle = NativeMethods.CreateFile("CONOUT$", NativeMethods.GENERIC_WRITE, NativeMethods.FILE_SHARE_WRITE,
                        IntPtr.Zero, NativeMethods.OPEN_EXISTING, 0, IntPtr.Zero);
                    if (handle == new IntPtr(-1)) return;
                    using var console = new FileStream(new SafeFileHandle(handle, ownsHandle: true), FileAccess.Write, 1);
                    WriteLine(console, text);
                    return;
                }
                using var stream = new FileStream(new SafeFileHandle(handle, ownsHandle: false), FileAccess.Write, 1);
                WriteLine(stream, text);
            }
            catch
            {
                // Nowhere to print; the exit code and the last-*.txt notes still say how it went.
            }
        }

        private static void WriteLine(Stream stream, string text)
        {
            byte[] bytes = new UTF8Encoding(false).GetBytes(text + Environment.NewLine);
            stream.Write(bytes);
            stream.Flush();
        }
    }
}

/// <summary>A command line mistake or refusal, reported to the caller as is.</summary>
public sealed class CommandException(string message) : Exception(message);

public enum CommandVerb { Record, Stop, Screenshot }

/// <summary>What to capture and how, parsed from <c>--record</c>, <c>--stop</c> or <c>--screenshot</c> arguments.</summary>
public sealed class CaptureCommand
{
    /// <summary>The <see cref="Screen"/> value for the whole virtual desktop.</summary>
    public const int AllScreens = -1;

    public CommandVerb Verb { get; private set; }
    public string? WindowTitle { get; private set; }
    /// <summary>In screen pixels, or measured from the window's top-left corner when a window is named too.</summary>
    public Int32Rect? Region { get; private set; }
    /// <summary>0 for the primary screen, <see cref="AllScreens"/> for all of them, otherwise 1-based from the left.</summary>
    public int? Screen { get; private set; }
    public double? Seconds { get; private set; }
    public double? Delay { get; private set; }
    public string? OutPath { get; private set; }
    /// <summary>Null follows the settings.</summary>
    public bool? Cursor { get; private set; }
    public bool Countdown { get; private set; } = true;
    public bool OpenEditor { get; private set; } = true;
    public bool SystemAudio { get; private set; } = true;
    public bool Microphone { get; private set; }

    private static readonly string[] RecordOnly = { "--seconds", "--no-countdown", "--no-audio", "--mic" };
    private static readonly string[] ScreenshotOnly = { "--delay", "--out" };

    public static CaptureCommand Parse(string[] args)
    {
        var verbs = new List<string>();
        var seen = new List<string>();
        var cmd = new CaptureCommand();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new CommandException($"{a} needs a value.");
            switch (a)
            {
                case "--record":
                case "--stop":
                case "--screenshot":
                    verbs.Add(a);
                    continue;
                case "--window":
                    cmd.WindowTitle = Next();
                    if (cmd.WindowTitle.Length == 0) throw new CommandException("--window needs part of a window title.");
                    break;
                case "--region": cmd.Region = ParseRegion(Next()); break;
                case "--screen":
                    cmd.Screen = 0;
                    if (i + 1 < args.Length && args[i + 1].Equals("all", StringComparison.OrdinalIgnoreCase))
                    {
                        cmd.Screen = AllScreens;
                        i++;
                    }
                    else if (i + 1 < args.Length && int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int n))
                    {
                        if (n < 1) throw new CommandException("--screen counts from 1.");
                        cmd.Screen = n;
                        i++;
                    }
                    break;
                case "--seconds":
                    cmd.Seconds = ParseSeconds(a, Next(), allowZero: false);
                    break;
                case "--delay":
                    cmd.Delay = ParseSeconds(a, Next(), allowZero: true);
                    break;
                case "--out":
                    cmd.OutPath = Next();
                    string ext = Path.GetExtension(cmd.OutPath).ToLowerInvariant();
                    if (ext is not (".png" or ".jpg" or ".jpeg")) throw new CommandException("--out needs a file name ending in .png or .jpg.");
                    if (!Path.IsPathFullyQualified(cmd.OutPath)) throw new CommandException("--out needs a full path.");
                    break;
                case "--cursor": cmd.Cursor = true; break;
                case "--no-cursor": cmd.Cursor = false; break;
                case "--no-countdown": cmd.Countdown = false; break;
                case "--no-editor": cmd.OpenEditor = false; break;
                case "--no-audio": cmd.SystemAudio = false; cmd.Microphone = false; break;
                case "--mic": cmd.Microphone = true; break;
                default: throw new CommandException($"Unknown option {a}.");
            }
            seen.Add(a);
        }
        if (verbs.Distinct().Count() != 1) throw new CommandException("Use one of --record, --stop or --screenshot.");
        string verb = verbs[0];
        cmd.Verb = verb switch { "--record" => CommandVerb.Record, "--stop" => CommandVerb.Stop, _ => CommandVerb.Screenshot };

        string? misplaced = cmd.Verb switch
        {
            CommandVerb.Stop => seen.FirstOrDefault(),
            CommandVerb.Record => seen.FirstOrDefault(ScreenshotOnly.Contains),
            _ => seen.FirstOrDefault(RecordOnly.Contains),
        };
        if (misplaced != null) throw new CommandException($"{misplaced} doesn't work with {verb}.");
        if (cmd.Verb == CommandVerb.Stop) return cmd;

        bool window = cmd.WindowTitle != null, region = cmd.Region != null, screen = cmd.Screen != null;
        bool oneTarget = (window ? 1 : 0) + (region ? 1 : 0) + (screen ? 1 : 0) == 1 || (window && region && !screen);
        if (!oneTarget)
        {
            string what = cmd.Verb == CommandVerb.Record ? "record" : "capture";
            throw new CommandException($"Say what to {what} with one of --window \"title\", --region x,y,w,h or --screen.");
        }
        return cmd;
    }

    private static double ParseSeconds(string option, string text, bool allowZero)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double s)
            || double.IsNaN(s) || s < 0 || (s == 0 && !allowZero) || s > 24 * 3600)
            throw new CommandException($"{option} needs a {(allowZero ? "" : "positive ")}number of seconds.");
        return s;
    }

    private static Int32Rect ParseRegion(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        var n = new int[4];
        if (parts.Length != 4 || !parts.Select((p, k) => int.TryParse(p, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[k])).All(ok => ok)
            || n[2] < 2 || n[3] < 2)
            throw new CommandException("--region needs x,y,width,height in screen pixels, e.g. 100,100,1280,720.");
        return new Int32Rect(n[0], n[1], n[2], n[3]);
    }

    /// <summary>Screens in the order <c>--screen n</c> counts them: left to right, then top to bottom.</summary>
    public static List<MonitorInfo> OrderScreens(IEnumerable<MonitorInfo> monitors) =>
        monitors.OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y).ToList();

    /// <summary>
    /// Finds the area to capture. A named window is restored if it's minimized (never resized or un-maximized)
    /// and brought to the front first.
    /// </summary>
    public async Task<RecordArea> ResolveAsync()
    {
        if (WindowTitle != null)
        {
            var window = WindowFinder.FindByTitle(WindowTitle)
                ?? throw new CommandException($"No window with \"{WindowTitle}\" in its title.");
            if (!WindowFinder.BringToFront(window.Handle))
                Log.Info($"Couldn't bring \"{window.Title}\" to the front; capturing its area anyway");
            await Task.Delay(300); // let a restore or activation animation settle
            var frame = WindowFinder.GetFrameBounds(window.Handle);
            var bounds = RectUtil.Intersect(frame, ScreenCapture.VirtualScreen);
            if (bounds.Width < 2 || bounds.Height < 2) throw new CommandException($"\"{window.Title}\" isn't on screen.");
            if (Region is { } inner)
            {
                var area = RectUtil.Intersect(new Int32Rect(frame.X + inner.X, frame.Y + inner.Y, inner.Width, inner.Height), bounds);
                if (area.Width < 2 || area.Height < 2)
                    throw new CommandException(FormattableString.Invariant(
                        $"That region is outside \"{window.Title}\", which is {frame.Width}x{frame.Height}."));
                bounds = area;
            }
            return new RecordArea(bounds, window.ProcessName);
        }
        if (Region is { } region)
        {
            var bounds = RectUtil.Intersect(region, ScreenCapture.VirtualScreen);
            if (bounds.Width < 2 || bounds.Height < 2) throw new CommandException("That region is off screen.");
            return new RecordArea(bounds, WindowFinder.GetForegroundProcessName());
        }
        if (Screen == AllScreens) return new RecordArea(ScreenCapture.VirtualScreen, null);
        var monitors = MonitorInfo.GetAll();
        var monitor = Screen is int n and > 0
            ? OrderScreens(monitors).ElementAtOrDefault(n - 1)
                ?? throw new CommandException($"There {(monitors.Count == 1 ? "is 1 screen" : $"are {monitors.Count} screens")}.")
            : monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        return new RecordArea(monitor.Bounds, null);
    }
}
