using System.Runtime.InteropServices;

namespace GGCopy;

/// <summary>
/// Lets a second launch hand control to the already-running instance.
/// A named EventWaitHandle is used because it works across different install paths
/// (development build vs installed copy) and needs no window lookup.
/// </summary>
internal static class InstanceSignaler
{
    private const string EventName = @"Global\GGCopy_Activate_{7D3E9B0A-5C6F-4B2E-9A1D-0C2E4F6A8B9C}";
    private static EventWaitHandle? _handle;
    private static RegisteredWaitHandle? _registration;

    /// <summary>Called by the second instance: signal the first, then exit.</summary>
    public static void ActivateExisting()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(EventName, out var handle))
            {
                using (handle) handle.Set();
            }
        }
        catch
        {
            // Nothing to signal (the running copy may predate this feature) — just exit.
        }
    }

    /// <summary>Called by the first instance: wait for activation requests forever.</summary>
    public static void CreateListener()
    {
        try
        {
            _handle = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
            _registration = ThreadPool.RegisterWaitForSingleObject(_handle, OnSignalled, null, -1, executeOnlyOnce: false);
        }
        catch (Exception ex)
        {
            GGCopy.Core.GGLog.Write("activation listener unavailable: " + ex.Message);
        }
    }

    private static void OnSignalled(object? state, bool timedOut)
    {
        // marshalled to the UI thread by GGCopyContext
        Activated?.Invoke();
    }

    /// <summary>Raised on a thread-pool thread when another instance asked us to come forward.</summary>
    public static event Action? Activated;
}
