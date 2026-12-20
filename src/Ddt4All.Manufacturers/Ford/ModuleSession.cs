using Ddt4All.Comms;
using Ddt4All.Comms.Diagnostics;

namespace Ddt4All.Manufacturers.Ford;

/// <summary>
/// Conversation with one module for jobs of several requests that belong together (a write with its backup and check, a service procedure).
/// Use <see cref="RunAsync"/>, which keeps everybody else off the adapter until the job is done.
/// </summary>
public sealed class ModuleSession
{
    private readonly IAddressableTransport _t;
    private readonly EcuAddress _address;

    internal ModuleSession(IAddressableTransport transport, ModuleDefinition module, EcuAddress? address = null)
    { _t = transport; Module = module; _address = address ?? module.Bus; }

    public ModuleDefinition Module { get; }
    public uint RequestId => Module.Bus.TxId;

    /// <summary>Runs the job with the adapter to itself. <paramref name="patient"/>: always wait the full adapter timeout, for writes, where a late answer must not look like none.</summary>
    public static Task<T> RunAsync<T>(IAddressableTransport transport, ModuleDefinition module, Func<ModuleSession, Task<T>> job, bool patient = false, CancellationToken ct = default)
    {
        var address = patient ? module.Bus with { FixedTiming = true } : module.Bus;
        return ModuleBus.For(transport).RunAsync(address, t => job(new ModuleSession(t, module, address)), ct);
    }

    private ValueTask OpenAsync(CancellationToken ct) => _address.Equals(_t.CurrentEcu) ? ValueTask.CompletedTask : _t.ConnectEcuAsync(_address, ct);

    public async ValueTask<byte[]> ReadDidAsync(ushort did, CancellationToken ct = default)
    {
        await OpenAsync(ct).ConfigureAwait(false);
        return await _t.ReadDataByIdentifierAsync(did, ct).ConfigureAwait(false);
    }

    public async ValueTask<byte[]> RequestAsync(byte[] request, CancellationToken ct = default)
    {
        await OpenAsync(ct).ConfigureAwait(false);
        return await _t.RequestAsync(request, ct).ConfigureAwait(false);
    }
}
