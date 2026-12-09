using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Threading;
using static LuminaHotkeys.Native;

namespace LuminaHotkeys;

/// <summary>
/// Lumina's admin-window helper. Windows doesn't show keyboard input in windows that run as administrator to
/// normal apps, so Lumina's own keyboard hook can't see its shortcuts while one is in front (and Win+Shift+S
/// opens Snipping Tool instead). This helper runs elevated from a scheduled task, watches for Lumina's
/// shortcuts only while such a window is in front, and tells Lumina over a pipe.
///
/// It stays deliberately small: it never writes to user-writable places, only accepts shortcuts that can't
/// double as a keylogger, reports which capture to start (never the key), and exits when Lumina goes away.
///
///   LuminaHotkeys.exe               run (started by the scheduled task)
///   LuminaHotkeys.exe --install S   copy into Program Files and register the task for user SID S (elevated)
///   LuminaHotkeys.exe --uninstall   remove the task and the copy (elevated)
/// </summary>
internal static class Program
{
    // Shared with Lumina (Services/AdminHotkeys.cs): keep these in step.
    private const int ProtocolVersion = 1;
    private const string TaskName = "Lumina Hotkey Helper";
    private const string ExeName = "LuminaHotkeys.exe";
    private static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Lumina Hotkey Helper");
    private static string PipeName => $"Lumina.Hotkeys.{Process.GetCurrentProcess().SessionId}";

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && args[0] == "--install") return Install(args.Length > 1 ? args[1] : null);
            if (args.Length > 0 && args[0] == "--uninstall") return Uninstall();
            return Run();
        }
        catch
        {
            return 1;
        }
    }

    // ---- Setup ------------------------------------------------------------------------------------------

    private static int Install(string? sid)
    {
        if (!IsElevated()) return 2;
        var user = sid != null ? new SecurityIdentifier(sid) : WindowsIdentity.GetCurrent().User!;

        StopRunning();
        string dir = InstallDir, target = Path.Combine(dir, ExeName);
        Directory.CreateDirectory(dir);
        string self = Environment.ProcessPath!;
        if (!string.Equals(Path.GetFullPath(self), target, StringComparison.OrdinalIgnoreCase))
            File.Copy(self, target, overwrite: true);

        // Program Files only takes writes from administrators, so the task file can't be swapped under us.
        string xml = Path.Combine(dir, "task.xml");
        File.WriteAllText(xml, TaskXml(user.Value, target), Encoding.Unicode);
        try
        {
            return Exec("schtasks.exe", $"/create /tn \"{TaskName}\" /xml \"{xml}\" /f") == 0 ? 0 : 3;
        }
        finally
        {
            File.Delete(xml);
        }
    }

    private static int Uninstall()
    {
        if (!IsElevated()) return 2;
        StopRunning();
        Exec("schtasks.exe", $"/delete /tn \"{TaskName}\" /f");
        try
        {
            if (Directory.Exists(InstallDir)) Directory.Delete(InstallDir, recursive: true);
        }
        catch
        {
            return 4;
        }
        return 0;
    }

    /// <summary>Ends a running helper so its exe can be replaced or removed.</summary>
    private static void StopRunning()
    {
        Exec("schtasks.exe", $"/end /tn \"{TaskName}\"");
        int self = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
        {
            using (p)
            {
                if (p.Id == self) continue;
                try
                {
                    p.Kill();
                    p.WaitForExit(3000);
                }
                catch
                {
                    // Already gone.
                }
            }
        }
    }

    /// <summary>
    /// No triggers: Lumina starts it when it starts. "Highest available" runs it elevated without a prompt, and
    /// the user may run (but not change) the task, which is what lets Lumina start it.
    /// </summary>
    private static string TaskXml(string sid, string exe) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo>
            <Author>Lumina</Author>
            <Description>Lets Lumina's capture shortcuts work while a window running as administrator is in front.</Description>
            <SecurityDescriptor>D:(A;;FA;;;BA)(A;;FA;;;SY)(A;;FRFX;;;{sid})</SecurityDescriptor>
          </RegistrationInfo>
          <Principals>
            <Principal id="Author">
              <UserId>{sid}</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>HighestAvailable</RunLevel>
            </Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <AllowHardTerminate>true</AllowHardTerminate>
            <StartWhenAvailable>false</StartWhenAvailable>
            <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
            <IdleSettings>
              <StopOnIdleEnd>false</StopOnIdleEnd>
              <RestartOnIdle>false</RestartOnIdle>
            </IdleSettings>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <Enabled>true</Enabled>
            <Hidden>false</Hidden>
            <RunOnlyIfIdle>false</RunOnlyIfIdle>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>4</Priority>
          </Settings>
          <Actions Context="Author">
            <Exec>
              <Command>{Escape(exe)}</Command>
            </Exec>
          </Actions>
        </Task>
        """;

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static int Exec(string tool, string args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool), args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode;
    }

    private static bool IsElevated() => IntegrityOf((uint)Environment.ProcessId) >= SECURITY_MANDATORY_HIGH_RID;

    // ---- Running ----------------------------------------------------------------------------------------

    private static readonly object WriteLock = new();
    private static StreamWriter? _writer;
    private static uint _hookThreadId;

    private static int Run()
    {
        using var single = new Mutex(true, @"Local\Lumina.HotkeyHelper", out bool first);
        if (!first) return 0;

        // Identification only: Lumina's end of the pipe can see who we are but can't act as us.
        using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        try
        {
            pipe.Connect(15000);
        }
        catch
        {
            return 0; // Lumina isn't running
        }
        var utf8 = new UTF8Encoding(false);
        _writer = new StreamWriter(pipe, utf8) { AutoFlush = true, NewLine = "\n" };
        using var reader = new StreamReader(pipe, utf8);
        Send($"hello {ProtocolVersion} {(IsElevated() ? 1 : 0)}");

        var thread = new Thread(Hook.Run) { IsBackground = true, Name = "Hook", Priority = ThreadPriority.Highest };
        thread.Start();

        try
        {
            while (reader.ReadLine() is { } line)
            {
                int space = line.IndexOf(' ');
                string verb = space < 0 ? line : line[..space], rest = space < 0 ? "" : line[(space + 1)..];
                if (verb == "quit") break;
                if (verb == "lumina") Hook.SetLumina(rest);
                else if (verb == "bindings") Hook.SetBindings(rest);
            }
        }
        catch
        {
            // Lumina went away.
        }

        if (_hookThreadId != 0) PostThreadMessageW(_hookThreadId, WM_QUIT, 0, 0);
        thread.Join(2000);
        return 0;
    }

    internal static void SetHookThread(uint id) => _hookThreadId = id;

    internal static void Send(string line)
    {
        lock (WriteLock)
        {
            try
            {
                _writer?.WriteLine(line);
            }
            catch
            {
                // Lumina went away; the read loop ends too.
            }
        }
    }
}
