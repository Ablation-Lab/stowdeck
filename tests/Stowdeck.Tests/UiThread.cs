using System.Windows;
using System.Windows.Threading;

namespace Stowdeck.Tests;

/// <summary>
/// One UI thread with the app's resources, shared by every test that needs real windows (a process can only have one WPF
/// Application). Tests that use it belong to the "UI" collection, so they never run at the same time.
/// </summary>
internal static class UiThread
{
    public const string Collection = "UI";

    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            try
            {
                var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.InitializeComponent();
                Theme.Apply(dark: true);
                ready.SetResult(Dispatcher.CurrentDispatcher);
            }
            catch (Exception ex)
            {
                ready.SetException(ex);
                return;
            }
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "test UI" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    });

    public static async Task Run(Func<Task> test)
    {
        var work = Ui.Value.InvokeAsync(test).Task.Unwrap();
        if (await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(60))) != work) throw new TimeoutException("the UI test hung");
        await work;
    }

    public static Task Run(Action test) => Run(() => { test(); return Task.CompletedTask; });
}

/// <summary>UI tests change things the whole process shares (the theme, the faked process start), so nothing else runs beside them.</summary>
[CollectionDefinition(UiThread.Collection, DisableParallelization = true)]
public sealed class UiCollection;
