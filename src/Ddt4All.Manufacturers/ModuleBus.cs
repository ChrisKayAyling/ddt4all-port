using System.Runtime.CompilerServices;
using Ddt4All.Comms;

namespace Ddt4All.Manufacturers;

/// <summary>
/// Serialises "select module + send" on one adapter, so a page polling one module and a fault read running over all modules
/// can never send a request to the wrong control unit. There is one instance per transport.
/// </summary>
public sealed class ModuleBus
{
    private static readonly ConditionalWeakTable<IAddressableTransport, ModuleBus> Instances = new();
    private readonly IAddressableTransport _transport;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private ModuleBus(IAddressableTransport transport) => _transport = transport;

    public static ModuleBus For(IAddressableTransport transport) =>
        transport is AddressedTransport a ? a.Bus : Instances.GetValue(transport, t => new ModuleBus(t));

    /// <summary>The module the user has open; raw terminal requests go there. Null when no module of a module-based maker is open.</summary>
    public EcuAddress? Selected { get; set; }

    /// <summary>Runs <paramref name="action"/> with the adapter pointed at <paramref name="address"/> and nobody else on the bus.</summary>
    public async Task<T> RunAsync<T>(EcuAddress address, Func<IAddressableTransport, Task<T>> action, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!address.Equals(_transport.CurrentEcu)) await _transport.ConnectEcuAsync(address, ct).ConfigureAwait(false);
            return await action(_transport).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>A view of the adapter that always talks to <paramref name="address"/>.</summary>
    public IAddressableTransport Bind(EcuAddress address) => new AddressedTransport(this, address);

    private sealed class AddressedTransport(ModuleBus bus, EcuAddress address) : IAddressableTransport
    {
        public ModuleBus Bus => bus;
        public EcuAddress? CurrentEcu => address;

        public ValueTask ConnectEcuAsync(EcuAddress ecu, CancellationToken ct = default) =>
            ecu.Equals(address) ? ValueTask.CompletedTask : throw new InvalidOperationException($"This connection is bound to {address.Name}.");

        public ValueTask CloseProtocolAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

        public async ValueTask<byte[]> RequestAsync(ReadOnlyMemory<byte> request, CancellationToken ct = default) =>
            await bus.RunAsync(address, async t => await t.RequestAsync(request, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

        /// <summary>The adapter belongs to the connection, not to this view.</summary>
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
