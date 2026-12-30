using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KeroTrade;

/// <summary>視窗擺放和全域快捷鍵用到的 Windows API。</summary>
public static partial class Native
{
    public const int WM_CLIPBOARDUPDATE = 0x031D, WM_HOTKEY = 0x0312, HotkeyId = 0x4B54;
    const uint MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_NOREPEAT = 0x4000, VK_D = 0x44;

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool RegisterHotKey(nint h, int id, uint mod, uint vk);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnregisterHotKey(nint h, int id);
    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint h, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetMonitorInfo(nint m, ref MONITORINFO i);
    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint h, nint after, int x, int y, int w, int ht, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint h, int cmd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetForegroundWindow(nint h);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool AddClipboardFormatListener(nint h);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool RemoveClipboardFormatListener(nint h);
    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint h, out uint pid);

    public static void ListenClipboard(nint h, bool on) { RemoveClipboardFormatListener(h); if (on) AddClipboardFormatListener(h); }

    public enum Source { Other, Game, Browser }
    static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase) { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "arc", "claude" };

    /// <summary>剛剛是在哪個程式按的 Ctrl+C。</summary>
    public static Source Foreground()
    {
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName.StartsWith("PathOfExile", StringComparison.OrdinalIgnoreCase) ? Source.Game : Browsers.Contains(p.ProcessName) ? Source.Browser : Source.Other;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return Source.Other; }
    }

    public static bool Hotkey(nint h, bool on)
    {
        UnregisterHotKey(h, HotkeyId);
        return !on || RegisterHotKey(h, HotkeyId, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_D);
    }

    /// <summary>貼到目前螢幕的左邊或右邊，高度填滿工作區。</summary>
    public static void Dock(nint h, bool left, double width)
    {
        var i = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(h, 2), ref i)) return;
        var w = (int)(width * GetDpiForWindow(h) / 96);
        SetWindowPos(h, 0, left ? i.Work.L : i.Work.R - w, i.Work.T, w, i.Work.B - i.Work.T, 0x0014); // NOZORDER | NOACTIVATE
    }

    public static void ShowExisting()
    {
        var me = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName("KeroTrade"))
            if (p.Id != me && p.MainWindowHandle != 0) { ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); }
    }
}
