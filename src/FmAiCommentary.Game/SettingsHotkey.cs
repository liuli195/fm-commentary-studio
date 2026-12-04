using System;
using System.Runtime.InteropServices;

namespace FmAiCommentary;

internal sealed class SettingsHotkey
{
    private const uint KeyDown = 0x0100;
    private const uint WindowDestroyed = 0x0082;
    private const uint F8 = 0x77;
    private const uint InjectedInput = 2;
    private const long ScanCode = 0x00FF0000;
    private const long WasDown = 1L << 30;

    // Keep the callback alive for as long as Windows can call it.
    public static SettingsHotkey Instance { get; } = new();

    private readonly WindowCallback callback;
    private nint window;
    private bool enabled;
    private int pendingWindowPresses;

    private SettingsHotkey() => callback = ReceiveMessage;

    public bool WasPressed(bool gamePress)
    {
        if (OperatingSystem.IsWindows())
        {
            var activeWindow = GetActiveWindow();
            if (activeWindow != 0 && activeWindow != window)
            {
                Detach();
                if (window == 0 && SetWindowSubclass(activeWindow, callback, 0, 0)) window = activeWindow;
            }
            if (activeWindow != 0 && activeWindow == window) enabled = true;
        }

        if (!enabled) pendingWindowPresses = 0;
        if (gamePress) return true;
        if (pendingWindowPresses == 0) return false;
        pendingWindowPresses--;
        return true;
    }

    private nint ReceiveMessage(nint handle, uint message, nuint key, nint flags, nuint id, nuint data)
    {
        // Virtual-key-only automation supplies no scan code. Unity still handles
        // physical keys and simulated keys that arrive through its input system.
        if (enabled && message == KeyDown && key == F8 && ((long)flags & (WasDown | ScanCode)) == 0 &&
            GetForegroundWindow() == handle && GetCurrentInputMessageSource(out var source) &&
            source.Origin == InjectedInput)
            pendingWindowPresses++;
        else if (message == WindowDestroyed)
        {
            RemoveWindowSubclass(handle, callback, id);
            window = 0;
            pendingWindowPresses = 0;
        }
        return DefSubclassProc(handle, message, key, flags);
    }

    public void Detach()
    {
        enabled = false;
        if (window != 0 && RemoveWindowSubclass(window, callback, 0)) window = 0;
        pendingWindowPresses = 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint WindowCallback(nint window, uint message, nuint key, nint flags, nuint id, nuint data);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetActiveWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [StructLayout(LayoutKind.Sequential)]
    private struct InputMessageSource
    {
        public uint DeviceType;
        public uint Origin;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCurrentInputMessageSource(out InputMessageSource source);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint window, WindowCallback callback, nuint id, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint window, WindowCallback callback, nuint id);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint window, uint message, nuint key, nint flags);
}
