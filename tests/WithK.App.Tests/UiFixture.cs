using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using WithK.App.Design;

namespace WithK.App.Tests;

[CollectionDefinition("ui")]
public sealed class UiTests : ICollectionFixture<UiFixture>;

/// <summary>Um thread STA com a aplicação WPF e o tema carregados. O WPF só aceita uma aplicação por processo.</summary>
public sealed class UiFixture : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);
    private readonly Thread _thread;
    private readonly BindingErrors _errors = new();
    private Dispatcher _dispatcher = null!;

    public UiFixture()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Theme.Apply(app.Resources, highContrast: false, animations: false);
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
            PresentationTraceSources.DataBindingSource.Listeners.Add(_errors);
            _dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "Interface de teste" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        if (!ready.Wait(Limit))
            throw new TimeoutException("O thread da interface não iniciou.");
    }

    public Dispatcher Dispatcher => _dispatcher;

    /// <summary>Executa no thread da interface e falha se houver qualquer erro de binding.</summary>
    public async Task Run(Func<Task> test)
    {
        _errors.Clear();
        await _dispatcher.InvokeAsync(test).Task.Unwrap().WaitAsync(Limit);
        Assert.Empty(_errors.Messages);
    }

    /// <summary>Espera layout, bindings e renderização pendentes.</summary>
    public static async Task Settle() => await Dispatcher.Yield(DispatcherPriority.ContextIdle);

    public static async Task Until(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(30))
                throw new TimeoutException("A condição esperada não aconteceu.");
            await Task.Delay(5);
        }
        await Settle();
    }

    public static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { IsVisible: false })
                continue;
            if (child is T match)
                yield return match;
            foreach (var inner in Find<T>(child))
                yield return inner;
        }
    }

    public void Dispose()
    {
        _dispatcher.InvokeShutdown();
        _thread.Join(TimeSpan.FromSeconds(10));
        _errors.Dispose();
    }

    private sealed class BindingErrors : TraceListener
    {
        private readonly List<string> _messages = [];

        public IReadOnlyList<string> Messages
        {
            get
            {
                lock (_messages)
                    return [.. _messages];
            }
        }

        public void Clear()
        {
            lock (_messages)
                _messages.Clear();
        }

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
            lock (_messages)
                _messages.Add(message ?? "");
        }
    }
}
