using System.Runtime.CompilerServices;
using Ddt4All.Comms;

namespace Ddt4All.Manufacturers;

/// <summary>How the adapter reaches a car's second CAN bus (Ford MS-CAN, OBD pins 3/11, 125 kbit/s).</summary>
public enum MsCanAccess
{
    /// <summary>Not at all. Requests for that bus are refused: sent anyway, they would go out on the main bus at the wrong speed and disturb it.</summary>
    None,
    /// <summary>Through a switch on the adapter that the user has to move.</summary>
    Manual,
    /// <summary>The adapter changes the pins by itself (OBDLink EX, vLinker FS).</summary>
    Automatic,
}

/// <summary>The module sits on a bus the adapter cannot reach (or the user did not move the switch). Nothing was sent.</summary>
public sealed class BusUnavailableException(CanSpeed speed, string message) : CommsException(message)
{
    public CanSpeed Speed => speed;
}

/// <summary>
/// Serialises "select module + send" on one adapter, so a page polling one module and a fault read running over all modules
/// can never send a request to the wrong control unit. There is one instance per transport.
/// </summary>
public sealed class ModuleBus
{
    private static readonly ConditionalWeakTable<IAddressableTransport, ModuleBus> Instances = new();
    /// <summary>After "no" to a switch question, requests for that bus fail without asking again for this long (a live view would ask without end).</summary>
    internal static readonly TimeSpan DeclineMemory = TimeSpan.FromSeconds(15);
    private readonly IAddressableTransport _transport;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _switchOnMsCan;
    private (bool MsCan, long Until)? _declined;

    private ModuleBus(IAddressableTransport transport) => _transport = transport;

    public static ModuleBus For(IAddressableTransport transport) =>
        transport is AddressedTransport a ? a.Bus : Instances.GetValue(transport, t => new ModuleBus(t));

    /// <summary>The module the user has open; raw terminal requests go there. Null when no module of a module-based maker is open.</summary>
    public EcuAddress? Selected { get; set; }

    /// <summary>What the adapter can do about a 125 kbit/s bus. Set by whoever made the connection; the safe default is nothing.</summary>
    public MsCanAccess MsCan { get; set; }
    /// <summary>Asks the user to move the adapter's switch (true: to MS-CAN, false: back to HS-CAN); returns whether it was done.</summary>
    public Func<bool, CancellationToken, Task<bool>>? AskForSwitch { get; set; }

    /// <summary>Runs <paramref name="action"/> with the adapter pointed at <paramref name="address"/> and nobody else on the bus.</summary>
    public async Task<T> RunAsync<T>(EcuAddress address, Func<IAddressableTransport, Task<T>> action, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureBusAsync(address, ct).ConfigureAwait(false);
            if (!address.Equals(_transport.CurrentEcu)) await _transport.ConnectEcuAsync(address, ct).ConfigureAwait(false);
            return await action(_transport).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task EnsureBusAsync(EcuAddress address, CancellationToken ct)
    {
        bool ms = address.Speed == CanSpeed.Kbps125;
        if (ms && MsCan == MsCanAccess.None)
            throw new BusUnavailableException(address.Speed, "This module is on MS-CAN, which the adapter is not set up to reach.");
        if (MsCan != MsCanAccess.Manual || ms == _switchOnMsCan) return;
        string name = ms ? "MS-CAN" : "HS-CAN";
        bool recent = _declined is { } d && d.MsCan == ms && Environment.TickCount64 < d.Until;
        if (recent || AskForSwitch is not { } ask || !await ask(ms, ct).ConfigureAwait(false))
        {
            if (!recent) _declined = (ms, Environment.TickCount64 + (long)DeclineMemory.TotalMilliseconds);
            throw new BusUnavailableException(address.Speed, $"The adapter's switch is not set to {name}.");
        }
        _switchOnMsCan = ms;
        _declined = null;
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
