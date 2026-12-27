namespace GGCopy;

/// <summary>
/// Message-only window (HWND_MESSAGE parent) — receives WM_HOTKEY and other notifications
/// without ever showing a window. Windows counterpart of Carbon's event handler target.
/// </summary>
internal sealed class MessageWindow : NativeWindow, IDisposable
{
    private readonly WndProcDelegate _callback;

    public MessageWindow(WndProcDelegate callback)
    {
        _callback = callback;
        var cp = new CreateParams
        {
            Caption = "GGCopyMessageWindow",
            Parent = new IntPtr(-3) // HWND_MESSAGE
        };
        CreateHandle(cp);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY)
        {
            _callback(Handle, m.Msg, m.WParam, m.LParam);
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero) DestroyHandle();
    }
}

internal delegate IntPtr WndProcDelegate(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

/// <summary>Marshals work to the WinForms UI thread (single static helper, no hidden Form required).</summary>
internal static class Ui
{
    private static SynchronizationContext? _context;
    private static readonly object Gate = new();

    public static void Install()
    {
        lock (Gate)
        {
            if (SynchronizationContext.Current == null) return;
            _context = SynchronizationContext.Current;
        }
    }

    public static void Post(Action action) => Post(_ => action(), null);

    public static void Post(SendOrPostCallback action, object? state)
    {
        SynchronizationContext? ctx;
        lock (Gate) ctx = _context;
        if (ctx != null) ctx.Post(action, state);
        else action(state);
    }
}