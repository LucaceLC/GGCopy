using System.Runtime.InteropServices;

namespace GGCopy;

/// <summary>
/// Reliable foreground activation for a borderless overlay.
/// Windows blocks SetForegroundWindow from a process that does not own the foreground; attaching
/// to the foreground thread's input queue first makes the switch stick, so the overlay actually
/// receives Enter / Esc / arrow keys.
/// </summary>
internal static class Foreground
{
    public static void Force(Form form)
    {
        var hWnd = form.Handle;
        try
        {
            var fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != hWnd)
            {
                Native.GetWindowThreadProcessId(fg, out _);
                var fgThread = Native.GetWindowThreadProcessId(fg, out _);
                var thisThread = Native.GetCurrentThreadId();
                if (fgThread != 0 && fgThread != thisThread)
                {
                    Native.AttachThreadInput(thisThread, fgThread, true);
                    try
                    {
                        Native.SetForegroundWindow(hWnd);
                        Native.BringWindowToTop(hWnd);
                        Native.SetFocus(hWnd);
                    }
                    finally
                    {
                        Native.AttachThreadInput(thisThread, fgThread, false);
                    }
                }
            }
            form.TopMost = true;
            Native.SetForegroundWindow(hWnd);
            Native.BringWindowToTop(hWnd);
            form.Activate();
        }
        catch
        {
            // Focus is best-effort; never let it break the capture flow.
        }
    }
}
