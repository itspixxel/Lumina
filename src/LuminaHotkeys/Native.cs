using System;
using System.Runtime.InteropServices;

namespace LuminaHotkeys;

internal static unsafe class Native
{
    public const int WH_KEYBOARD_LL = 13;
    public const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
    public const uint WM_QUIT = 0x0012;
    public const uint LLKHF_INJECTED = 0x10;
    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const byte VK_DUMMY = 0xE8; // unassigned, so it does nothing
    public const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_PAUSE = 0x13;
    public const int VK_SNAPSHOT = 0x2C, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_SCROLL = 0x91;
    public const int VK_F1 = 0x70, VK_F24 = 0x87;

    public const int SECURITY_MANDATORY_MEDIUM_RID = 0x2000;
    public const int SECURITY_MANDATORY_HIGH_RID = 0x3000;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint TOKEN_QUERY = 0x0008;
    private const int TokenIntegrityLevel = 25;

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public uint vkCode, scanCode, flags, time;
        public nint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam, lParam;
        public uint time;
        public int x, y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern nint SetWindowsHookExW(int idHook, nint lpfn, nint hMod, uint dwThreadId);
    [DllImport("user32.dll")] public static extern int UnhookWindowsHookEx(nint hhk);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern int GetMessageW(MSG* lpMsg, nint hWnd, uint min, uint max);
    [DllImport("user32.dll")] public static extern int PostThreadMessageW(uint idThread, uint msg, nint wParam, nint lParam);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);
    [DllImport("user32.dll")] public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, nuint dwExtraInfo);
    [DllImport("user32.dll")] public static extern int AllowSetForegroundWindow(uint dwProcessId);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);

    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, int inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern int CloseHandle(nint handle);
    [DllImport("advapi32.dll")] private static extern int OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll")] private static extern int GetTokenInformation(nint token, int cls, void* info, int length, out int returned);
    [DllImport("advapi32.dll")] private static extern byte* GetSidSubAuthorityCount(nint sid);
    [DllImport("advapi32.dll")] private static extern uint* GetSidSubAuthority(nint sid, uint index);

    /// <summary>A process's integrity level (0x2000 medium, 0x3000 high...), or -1 if it can't be read.</summary>
    public static int IntegrityOf(uint pid)
    {
        nint process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if (process == 0) return -1;
        try
        {
            if (OpenProcessToken(process, TOKEN_QUERY, out nint token) == 0) return -1;
            try
            {
                byte* buffer = stackalloc byte[128];
                if (GetTokenInformation(token, TokenIntegrityLevel, buffer, 128, out _) == 0) return -1;
                nint sid = *(nint*)buffer; // TOKEN_MANDATORY_LABEL.Label.Sid
                byte count = *GetSidSubAuthorityCount(sid);
                return count == 0 ? -1 : (int)*GetSidSubAuthority(sid, (uint)(count - 1));
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }
}
