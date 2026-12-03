using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace ConvertStudio;

/// <summary>
/// Custom entry point that keeps Convert Studio to a single running instance. A second launch (for example
/// "Open with" from Explorer while the app is already open) hands its files to the running window and exits.
/// This avoids two queues competing for the same temporary files and two simultaneous Store purchase dialogs.
/// </summary>
public static partial class Program
{
    private const string InstanceKey = "ConvertStudio.Main";

    [STAThread]
    private static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (RedirectToRunningInstance()) return 0;

        Application.Start(callback =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });
        return 0;
    }

    private static bool RedirectToRunningInstance()
    {
        AppInstance main;
        try
        {
            main = AppInstance.FindOrRegisterForKey(InstanceKey);
        }
        catch (COMException)
        {
            return false; // instancing unavailable: run normally rather than refusing to start
        }

        if (main.IsCurrent)
        {
            main.Activated += (_, e) => App.OnRedirectedActivation(e);
            return false;
        }

        // Allow the running instance to bring its window to the front, then pass our activation to it.
        AllowSetForegroundWindow((uint)main.ProcessId);
        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        using var done = new ManualResetEventSlim();
        // Redirect on a worker thread: blocking the STA thread on this call can deadlock.
        _ = Task.Run(async () =>
        {
            try { await main.RedirectActivationToAsync(activation); }
            catch (COMException) { }
            finally { done.Set(); }
        });
        done.Wait(TimeSpan.FromSeconds(10));
        return true;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}
