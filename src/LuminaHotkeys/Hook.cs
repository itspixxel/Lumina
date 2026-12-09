using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using static LuminaHotkeys.Native;

namespace LuminaHotkeys;

/// <summary>
/// The keyboard hook. It only acts while the window in front runs at a higher integrity level than Lumina,
/// which is exactly when Lumina's own hook is blind; everywhere else Lumina handles its shortcuts itself.
/// </summary>
internal static unsafe class Hook
{
    // Same bits as Lumina's HotkeyModifiers.
    private const int Ctrl = 1, Alt = 2, Shift = 4, Win = 8;
    private const int MaxBindings = 16;

    private readonly record struct Binding(int Modifiers, int Key, int Mode);

    private static volatile Binding[] _bindings = Array.Empty<Binding>();
    private static volatile int _luminaPid;
    private static volatile int _luminaRid = SECURITY_MANDATORY_MEDIUM_RID;
    private static nint _hook;
    private static int _swallowUp;
    private static nint _lastForeground;
    private static bool _lastAbove;

    public static void Run()
    {
        Program.SetHookThread(GetCurrentThreadId());
        _hook = SetWindowsHookExW(WH_KEYBOARD_LL, (nint)(delegate* unmanaged<int, nint, nint, nint>)&Callback,
            GetModuleHandleW(null), 0);
        if (_hook == 0)
        {
            Program.Send($"log Keyboard hook failed: {Marshal.GetLastPInvokeError()}");
            return;
        }
        MSG msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0) { }
        UnhookWindowsHookEx(_hook);
    }

    /// <summary>"pid rid": Lumina's process and its integrity level.</summary>
    public static void SetLumina(string text)
    {
        var parts = text.Split(' ');
        if (parts.Length < 2 || !int.TryParse(parts[0], out int pid) || !int.TryParse(parts[1], out int rid)) return;
        _luminaPid = pid;
        _luminaRid = rid;
        _lastForeground = 0;
    }

    /// <summary>"mods,key,mode;..." Anything that could be used to watch ordinary typing is dropped.</summary>
    public static void SetBindings(string text)
    {
        var list = new List<Binding>();
        foreach (var item in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = item.Split(',');
            if (f.Length != 3 || !int.TryParse(f[0], out int mods) || !int.TryParse(f[1], out int key)
                || !int.TryParse(f[2], out int mode)) continue;
            if (key <= 0 || key > 0xFE || IsModifier(key)) continue;
            bool chord = (mods & (Ctrl | Alt | Win)) != 0;
            if (!chord && !CanStandAlone(key)) continue;
            list.Add(new Binding(mods & (Ctrl | Alt | Shift | Win), key, mode));
            if (list.Count == MaxBindings) break;
        }
        _bindings = list.ToArray();
    }

    private static bool CanStandAlone(int vk) =>
        vk is VK_SNAPSHOT or VK_PAUSE or VK_SCROLL or >= VK_F1 and <= VK_F24;

    private static bool IsModifier(int vk) =>
        vk is VK_SHIFT or VK_CONTROL or VK_MENU or VK_LWIN or VK_RWIN or >= 0xA0 and <= 0xA5;

    private static int HeldModifiers()
    {
        int mods = 0;
        if (IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN)) mods |= Win;
        if (IsKeyDown(VK_CONTROL)) mods |= Ctrl;
        if (IsKeyDown(VK_MENU)) mods |= Alt;
        if (IsKeyDown(VK_SHIFT)) mods |= Shift;
        return mods;
    }

    private static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>Whether the window in front is out of reach of Lumina's own hook.</summary>
    private static bool ForegroundIsAboveLumina()
    {
        nint fg = GetForegroundWindow();
        if (fg == 0) return false;
        if (fg == _lastForeground) return _lastAbove;
        GetWindowThreadProcessId(fg, out uint pid);
        if (pid == 0) return false;
        int rid = IntegrityOf(pid);
        // Even an elevated helper can't open protected processes; those sit above Lumina too.
        _lastAbove = rid < 0 || rid > _luminaRid;
        _lastForeground = fg;
        return _lastAbove;
    }

    [UnmanagedCallersOnly]
    private static nint Callback(int nCode, nint wParam, nint lParam)
    {
        try
        {
            if (nCode >= 0 && Handle((int)wParam, (KBDLLHOOKSTRUCT*)lParam)) return 1;
        }
        catch
        {
            // Never let a hook error reach Windows.
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>True to swallow the key. Mirrors Lumina's own hook (Services/KeyboardHook.cs).</summary>
    private static bool Handle(int msg, KBDLLHOOKSTRUCT* k)
    {
        bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN, up = msg is WM_KEYUP or WM_SYSKEYUP;
        if ((k->flags & LLKHF_INJECTED) != 0 || !(down || up)) return false;
        int vk = (int)k->vkCode;

        // The key-up of a key we claimed, even if the modifiers were let go first.
        if (up && vk == _swallowUp)
        {
            _swallowUp = 0;
            return true;
        }
        if (IsModifier(vk) || _bindings.Length == 0 || _luminaPid == 0) return false;
        if (!down && vk != VK_SNAPSHOT) return false;
        if (!ForegroundIsAboveLumina()) return false;

        int mods = HeldModifiers();
        foreach (var b in _bindings)
        {
            if (b.Key != vk || b.Modifiers != mods) continue;
            if (down)
            {
                if (_swallowUp != vk) // ignore auto-repeat
                {
                    _swallowUp = vk;
                    Fire(b.Mode);
                }
                return true;
            }
            // Some keyboards only report the key-up for Print Screen.
            Fire(b.Mode);
            return true;
        }
        return false;
    }

    private static void Fire(int mode)
    {
        // A key of our own keeps Win/Alt from opening Start or the menu bar on release, and makes this process the
        // last to give input, which is what lets it hand the foreground over to Lumina.
        keybd_event(VK_DUMMY, 0, 0, 0);
        keybd_event(VK_DUMMY, 0, KEYEVENTF_KEYUP, 0);
        ThreadPool.UnsafeQueueUserWorkItem(static m =>
        {
            AllowSetForegroundWindow((uint)_luminaPid);
            Program.Send($"fire {m}");
        }, mode, preferLocal: false);
    }
}
