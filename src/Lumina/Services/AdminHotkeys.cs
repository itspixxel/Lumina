using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Lumina.Capture;

namespace Lumina.Services;

/// <summary>
/// Keeps the capture shortcuts working while a window that runs as administrator is in front (Task Manager,
/// an admin terminal, Lossless Scaling...). Windows hides keyboard input in those windows from normal apps, so
/// <see cref="KeyboardHook"/> can't see it there, and Windows' own Win+Shift+S / Win+Shift+R can't be taken over
/// with RegisterHotKey either. The fix is a small helper (src/LuminaHotkeys, built into Lumina.exe as a
/// resource) that runs elevated from a scheduled task, copied into Program Files so nothing user-writable ever
/// runs elevated. Setting it up asks for admin once; after that Lumina starts it without a prompt and it
/// reports each shortcut over a pipe.
/// </summary>
public sealed class AdminHotkeys : IDisposable
{
    // Shared with the helper (src/LuminaHotkeys/Program.cs): keep these in step.
    private const int ProtocolVersion = 1;
    private const string TaskName = "Lumina Hotkey Helper";
    private const string ExeName = "LuminaHotkeys.exe";
    private const int HighIntegrity = 0x3000;

    private static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lumina Hotkey Helper");
    private static string InstalledExe => Path.Combine(InstallDir, ExeName);
    private static string PipeName => $"Lumina.Hotkeys.{Process.GetCurrentProcess().SessionId}";

    private readonly Dispatcher _dispatcher;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _writeLock = new();
    private StreamWriter? _writer;
    private HotkeyBinding[] _bindings = Array.Empty<HotkeyBinding>();

    public AdminHotkeys(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>Raised on the UI thread when the helper sees a capture shortcut in an admin window.</summary>
    public event Action<CaptureMode>? CaptureRequested;

    /// <summary>Raised on the UI thread when the helper connects or goes away.</summary>
    public event Action? StateChanged;

    /// <summary>The helper is running and talking to Lumina.</summary>
    public bool IsConnected { get; private set; }

    /// <summary>The installed helper speaks an older protocol than this Lumina; setting it up again fixes it.</summary>
    public bool NeedsUpdate { get; private set; }

    public static bool IsInstalled => File.Exists(InstalledExe);

    /// <summary>This Lumina.exe carries the helper (builds made without the C++ tools for Native AOT don't).</summary>
    public static bool IsBundled => typeof(AdminHotkeys).Assembly.GetManifestResourceInfo(ExeName) != null;

    /// <summary>Lumina itself runs as administrator, so its own hook already sees every window.</summary>
    public static bool NotNeeded { get; } = OwnIntegrity() >= HighIntegrity;

    public void Start()
    {
        if (NotNeeded) return;
        _ = Task.Run(ListenAsync);
        if (IsInstalled) Launch();
    }

    public void SetBindings(System.Collections.Generic.IEnumerable<HotkeyBinding> bindings)
    {
        _bindings = bindings.Where(b => b.Key != 0).Select(b => b.Clone()).ToArray();
        SendBindings();
    }

    // ---- Setup --------------------------------------------------------------------------------------------

    /// <summary>Copies the helper into Program Files and registers its task (one admin prompt), then starts it.</summary>
    public async Task<bool> InstallAsync()
    {
        string? exe = ExtractBundled();
        if (exe == null) return false;
        string sid = WindowsIdentity.GetCurrent().User!.Value;
        int? code = await Task.Run(() => RunElevated(exe, $"--install {sid}"));
        if (code != 0)
        {
            if (code != null) Log.Info($"Setting up the admin hotkey helper failed ({code})");
            return false;
        }
        NeedsUpdate = false;
        Launch();
        return true;
    }

    /// <summary>Removes the helper and its task (one admin prompt).</summary>
    public async Task<bool> UninstallAsync()
    {
        Send("quit");
        return await Task.Run(RemoveInstalled);
    }

    /// <summary>For the uninstaller: removes the helper, asking for admin. Returns whether it's gone.</summary>
    public static bool RemoveInstalled()
    {
        if (!IsInstalled) return true;
        string? exe = ExtractBundled();
        if (exe == null) return false;
        int? code = RunElevated(exe, "--uninstall");
        if (code != 0 && code != null) Log.Info($"Removing the admin hotkey helper failed ({code})");
        return code == 0;
    }

    /// <summary>Waits briefly for the helper to connect, for feedback right after setting it up.</summary>
    public async Task<bool> WaitForConnectionAsync(TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (!IsConnected && DateTime.UtcNow < end) await Task.Delay(100);
        return IsConnected;
    }

    private static string? ExtractBundled()
    {
        using var resource = typeof(AdminHotkeys).Assembly.GetManifestResourceStream(ExeName);
        if (resource == null) return null;
        string path = Path.Combine(AppPaths.TempDir, ExeName);
        try
        {
            using var file = File.Create(path);
            resource.CopyTo(file);
            return path;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Extracting the admin hotkey helper");
            return null;
        }
    }

    /// <summary>Runs an exe through the admin prompt and waits. Null if the prompt was declined.</summary>
    private static int? RunElevated(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        try
        {
            using var p = Process.Start(psi);
            if (p == null) return -1;
            p.WaitForExit();
            return p.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return null; // the user said no
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Running the admin hotkey helper");
            return -1;
        }
    }

    /// <summary>Starts the helper through its task. The task runs elevated without a prompt.</summary>
    private static void Launch() => Task.Run(() =>
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), $"/run /tn \"{TaskName}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            string error = p.StandardError.ReadToEnd();
            p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) Log.Info($"Couldn't start the admin hotkey helper: {error.Trim()}");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Starting the admin hotkey helper");
        }
    });

    // ---- Talking to the helper ----------------------------------------------------------------------------

    private async Task ListenAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = CreatePipe();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Admin hotkey pipe");
                return;
            }
            using (pipe)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(_cts.Token);
                    await ServeAsync(pipe);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "Admin hotkey helper connection");
                }
            }
            lock (_writeLock) _writer = null;
            SetConnected(false);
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
        return NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0, security);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        var utf8 = new UTF8Encoding(false);
        using var reader = new StreamReader(pipe, utf8);
        var writer = new StreamWriter(pipe, utf8) { AutoFlush = true, NewLine = "\n" };

        // "hello <protocol> <elevated 0/1>"
        var hello = (await reader.ReadLineAsync(_cts.Token))?.Split(' ');
        if (hello is not ["hello", var version, var elevated]) return;
        if (version != ProtocolVersion.ToString())
        {
            Log.Info($"The admin hotkey helper is out of date (protocol {version}); set it up again in Settings");
            NeedsUpdate = true;
            writer.WriteLine("quit");
            _ = _dispatcher.BeginInvoke(() => StateChanged?.Invoke());
            return;
        }
        if (elevated != "1") Log.Info("The admin hotkey helper isn't running as administrator, so it can't help");

        lock (_writeLock) _writer = writer;
        Send($"lumina {Environment.ProcessId} {OwnIntegrity()}");
        SendBindings();
        SetConnected(true);

        while (await reader.ReadLineAsync(_cts.Token) is { } line)
        {
            if (line.StartsWith("fire ") && int.TryParse(line.AsSpan(5), out int m) && Enum.IsDefined((CaptureMode)m))
                _ = _dispatcher.BeginInvoke(() => CaptureRequested?.Invoke((CaptureMode)m));
            else if (line.StartsWith("log "))
                Log.Info($"Admin hotkey helper: {line[4..]}");
        }
    }

    private void SendBindings() =>
        Send("bindings " + string.Join(";", _bindings.Select(b => $"{(int)b.Modifiers},{b.Key},{(int)b.Mode}")));

    private void Send(string line)
    {
        lock (_writeLock)
        {
            try
            {
                _writer?.WriteLine(line);
            }
            catch
            {
                // The helper went away; the read loop notices.
            }
        }
    }

    private void SetConnected(bool connected)
    {
        if (IsConnected == connected) return;
        IsConnected = connected;
        _dispatcher.BeginInvoke(() => StateChanged?.Invoke());
    }

    public void Dispose()
    {
        Send("quit");
        _cts.Cancel();
    }

    // ---- Integrity level ----------------------------------------------------------------------------------

    private const uint TOKEN_QUERY = 0x0008;
    private const int TokenIntegrityLevel = 25;

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] private static extern unsafe bool GetTokenInformation(IntPtr token, int cls, void* info, int length, out int returned);
    [DllImport("advapi32.dll")] private static extern unsafe byte* GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("advapi32.dll")] private static extern unsafe uint* GetSidSubAuthority(IntPtr sid, uint index);

    /// <summary>This process's integrity level: 0x2000 normally, 0x3000 when run as administrator.</summary>
    private static unsafe int OwnIntegrity()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, out IntPtr token)) return 0x2000;
        try
        {
            byte* buffer = stackalloc byte[128];
            if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, 128, out _)) return 0x2000;
            IntPtr sid = *(IntPtr*)buffer; // TOKEN_MANDATORY_LABEL.Label.Sid
            byte count = *GetSidSubAuthorityCount(sid);
            return count == 0 ? 0x2000 : (int)*GetSidSubAuthority(sid, (uint)(count - 1));
        }
        finally
        {
            CloseHandle(token);
        }
    }
}
