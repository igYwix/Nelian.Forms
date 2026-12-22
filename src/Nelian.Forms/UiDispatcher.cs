using System.Collections.Concurrent;
using Photino.NET;

namespace Nelian.Forms;

/// <summary>
/// UI-thread dispatcher for the Photino windows, the counterpart of WinForms' BeginInvoke /
/// WindowsFormsSynchronizationContext: <c>await</c> in an event handler resumes on the UI thread,
/// and control properties can be set from any thread.
/// </summary>
public static class UiDispatcher
{
    private static PhotinoWindow? _window;
    private static int _uiThreadId = -1;
    private static readonly ConcurrentQueue<Action> Queue = new();
    private static int _scheduled;

    /// <summary>True on the thread that runs <see cref="Application.Run(Form)"/>.</summary>
    public static bool IsUiThread => Environment.CurrentManagedThreadId == _uiThreadId;

    /// <summary>Raised for exceptions thrown by posted work. Unhandled ones go to stderr.</summary>
    public static event Action<Exception>? UnhandledException;

    internal static void Install()
    {
        _uiThreadId = Environment.CurrentManagedThreadId;
        SynchronizationContext.SetSynchronizationContext(new Context());
    }

    /// <summary>
    /// Embedding (<see cref="Hosting.EmbeddedHost"/>) in an app that runs its own Photino window: posted work runs
    /// on that window's thread. Call on the UI thread (e.g. from the window-created handler). The app's own
    /// SynchronizationContext stays.
    /// </summary>
    public static void UseWindow(PhotinoWindow window)
    {
        _uiThreadId = Environment.CurrentManagedThreadId;
        Attach(window);
    }

    internal static void Attach(PhotinoWindow window)
    {
        _window ??= window;
        if (!Queue.IsEmpty)
            Schedule();
    }

    internal static void Detach(PhotinoWindow window)
    {
        if (ReferenceEquals(_window, window))
            _window = null;
    }

    /// <summary>Tests: run posted work inline (serialized) instead of on a window's thread.</summary>
    internal static bool InlineForTests;
    private static readonly object InlineLock = new();

    /// <summary>Queues work on the UI thread and returns immediately.</summary>
    public static void Post(Action action)
    {
        if (InlineForTests)
        {
            lock (InlineLock)
            {
                try { action(); }
                catch (Exception ex) { Report(ex); }
            }
            return;
        }
        Queue.Enqueue(action);
        if (_window != null)
            Schedule();
    }

    /// <summary>Runs work on the UI thread now if this is the UI thread, otherwise queues it.</summary>
    public static void Run(Action action)
    {
        if (IsUiThread) action();
        else Post(action);
    }

    private static void Schedule()
    {
        if (Interlocked.Exchange(ref _scheduled, 1) == 1)
            return;

        // PhotinoWindow.Invoke runs inline on the UI thread and blocks elsewhere:
        // hop through the pool so Post() never blocks the caller.
        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            var window = _window;
            if (window == null)
            {
                Interlocked.Exchange(ref _scheduled, 0);
                return;
            }
            try { window.Invoke(Drain); }
            catch { Interlocked.Exchange(ref _scheduled, 0); }
        }, null);
    }

    private static void Drain()
    {
        Interlocked.Exchange(ref _scheduled, 0);
        int budget = 512;
        while (budget-- > 0 && Queue.TryDequeue(out var action))
        {
            try { action(); }
            catch (Exception ex) { Report(ex); }
        }
        if (!Queue.IsEmpty)
            Schedule();
    }

    internal static void Report(Exception ex)
    {
        if (UnhandledException != null) UnhandledException(ex);
        else Console.Error.WriteLine("[Nelian.Forms] " + ex);
    }

    private sealed class Context : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => UiDispatcher.Post(() => d(state));

        public override void Send(SendOrPostCallback d, object? state)
        {
            if (IsUiThread) { d(state); return; }
            using var done = new ManualResetEventSlim();
            Exception? error = null;
            UiDispatcher.Post(() =>
            {
                try { d(state); }
                catch (Exception ex) { error = ex; }
                finally { done.Set(); }
            });
            done.Wait();
            if (error != null) throw new InvalidOperationException(error.Message, error);
        }

        public override SynchronizationContext CreateCopy() => this;
    }
}
