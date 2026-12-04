using System;
using System.Runtime.InteropServices;

namespace FmAiCommentary;

internal sealed class SettingsHotkey
{
    private const uint KeyDown = 0x0100;
    private const uint WindowDestroyed = 0x0082;
    private const uint F8 = 0x77;
    private const long WasDown = 1L << 30;
    private const double DuplicateWindowSeconds = 0.15;

    // Keep the callback alive for as long as Windows can call it.
    public static SettingsHotkey Instance { get; } = new();

    private readonly WindowCallback callback;
    private nint window;
    private bool enabled;
    private bool pressed;
    private double lastWindowPress = double.NegativeInfinity;
    private double lastGamePress = double.NegativeInfinity;

    private SettingsHotkey() => callback = ReceiveMessage;

    public bool WasPressed(bool gamePress, double now)
    {
        enabled = true;
        if (window == 0 && OperatingSystem.IsWindows())
        {
            var activeWindow = GetActiveWindow();
            if (activeWindow != 0 && SetWindowSubclass(activeWindow, callback, 0, 0)) window = activeWindow;
        }

        var windowPress = pressed;
        pressed = false;
        // The same press can reach both Windows and Unity on neighboring frames.
        var isNewPress = (windowPress && now - lastGamePress > DuplicateWindowSeconds) ||
            (gamePress && now - lastWindowPress > DuplicateWindowSeconds);
        if (windowPress) lastWindowPress = now;
        if (gamePress) lastGamePress = now;
        return isNewPress;
    }

    private nint ReceiveMessage(nint handle, uint message, nuint key, nint flags, nuint id, nuint data)
    {
        if (enabled && message == KeyDown && key == F8 && ((long)flags & WasDown) == 0)
            pressed = true;
        else if (message == WindowDestroyed)
        {
            RemoveWindowSubclass(handle, callback, id);
            window = 0;
            pressed = false;
        }
        return DefSubclassProc(handle, message, key, flags);
    }

    public void Detach()
    {
        enabled = false;
        if (window != 0 && RemoveWindowSubclass(window, callback, 0)) window = 0;
        pressed = false;
        lastWindowPress = lastGamePress = double.NegativeInfinity;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint WindowCallback(nint window, uint message, nuint key, nint flags, nuint id, nuint data);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetActiveWindow();

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint window, WindowCallback callback, nuint id, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint window, WindowCallback callback, nuint id);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint window, uint message, nuint key, nint flags);
}
