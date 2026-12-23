using System.Runtime.InteropServices;

namespace WithK.App.Services;

public enum InstanceResult
{
    /// <summary>Esta é a única janela.</summary>
    First,

    /// <summary>Já havia uma, e ela foi chamada para a frente.</summary>
    AlreadyOpen,

    /// <summary>Já há uma aberta como administrador. O Windows não deixa esta falar com ela.</summary>
    OpenAsAdministrator,
}

/// <summary>
/// Uma janela por usuário e sessão do Windows. Os nomes somem sozinhos quando o programa termina, mesmo à força.
/// Precisa ser criado e liberado no mesmo thread.
/// </summary>
public sealed partial class SingleInstance : IDisposable
{
    /// <summary>Quanto esperar pela resposta da janela aberta, ou pelo fim dela se estiver fechando.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    private readonly Mutex? _owner;
    private readonly EventWaitHandle? _call;
    private readonly EventWaitHandle? _answer;
    private RegisteredWaitHandle? _listener;

    public SingleInstance(string name = "WithK")
    {
        try
        {
            _owner = new Mutex(false, $@"Local\{name}.Instance");
            _call = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}.Show");
            _answer = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}.Shown");
        }
        catch (UnauthorizedAccessException)
        {
            Result = InstanceResult.OpenAsAdministrator;
            return;
        }
        Result = Enter(_owner, _call, _answer);
    }

    public InstanceResult Result { get; }

    /// <summary>Chama <paramref name="show"/> a cada nova tentativa de abrir, inclusive as anteriores a esta chamada.</summary>
    public void Listen(Action show)
    {
        ArgumentNullException.ThrowIfNull(show);
        if (Result != InstanceResult.First || _listener is not null)
            throw new InvalidOperationException("Só a primeira janela atende, e uma vez.");
        _listener = ThreadPool.RegisterWaitForSingleObject(_call!, (_, _) =>
        {
            show();
            _answer!.Set();
        }, null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _listener?.Unregister(null);
        if (Result == InstanceResult.First)
            _owner!.ReleaseMutex();
        _answer?.Dispose();
        _call?.Dispose();
        _owner?.Dispose();
    }

    private static InstanceResult Enter(Mutex owner, EventWaitHandle call, EventWaitHandle answer)
    {
        try
        {
            if (owner.WaitOne(0))
                return InstanceResult.First;
            // Quem o usuário acabou de abrir pode ceder a vez à outra janela; sem isto, ela só piscaria na barra de tarefas.
            _ = NativeMethods.AllowSetForegroundWindow(NativeMethods.AnyProcess);
            call.Set();
            // Se a outra janela estava fechando, esta assume o lugar em vez de sumir sem mostrar nada.
            return WaitHandle.WaitAny([answer, owner], Patience) == 1 ? InstanceResult.First : InstanceResult.AlreadyOpen;
        }
        catch (AbandonedMutexException)
        {
            // A anterior terminou à força: a vez passa para esta.
            return InstanceResult.First;
        }
    }

    private static partial class NativeMethods
    {
        internal const uint AnyProcess = uint.MaxValue;

        [LibraryImport("user32.dll")]
        internal static partial int AllowSetForegroundWindow(uint processId);
    }
}
