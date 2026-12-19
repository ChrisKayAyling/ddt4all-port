using Ddt4All.Comms.Diagnostics;
using Ddt4All.Comms.Elm;
using Ddt4All.Comms.Simulation;

namespace Ddt4All.Manufacturers.Tests;

/// <summary>A maker's simulated car behind a software ELM327 and the real ELM driver.</summary>
internal sealed class Car : IAsyncDisposable
{
    public required ManufacturerProfile Profile { get; init; }
    public required ElmTransport Elm { get; init; }
    public required SimulatedElm Device { get; init; }
    public required SimulatedBus Bus { get; init; }
    public ModuleDiagnostics Diag => new(Profile, Elm);
    public ModuleDefinition this[string key] => Profile.FindModule(key)!;
    public FakeCanEcu Ecu(string key) => Bus.Ecus.OfType<FakeCanEcu>().First(e => e.ResponseId == this[key].Bus.RxId);

    public Task<byte[]> AskAsync(ModuleDefinition m, byte[] request) => ModuleBus.For(Elm).RunAsync(m.Bus, async t => await t.RequestPositiveAsync(request));

    public static async Task<Car> ConnectAsync(ManufacturerId id, SimulatedBus? bus = null)
    {
        var profile = ManufacturerRegistry.Get(id);
        bus ??= profile.CreateSimulatedBus()!;
        var (host, device) = SimulatedElm.Create(bus);
        var elm = await ElmTransport.ConnectAsync(host, new ElmOptions { RequestTimeout = TimeSpan.FromSeconds(3), PendingTimeout = TimeSpan.FromSeconds(3) });
        return new Car { Profile = profile, Elm = elm, Device = device, Bus = bus };
    }

    public async ValueTask DisposeAsync() { await Elm.DisposeAsync(); await Device.DisposeAsync(); }
}

/// <summary>Sees every frame the tester puts on the bus.</summary>
internal sealed class Spy(Action<BusFrame> seen) : ISimulatedEcu
{
    public string Name => "spy";
    public void OnFrame(BusFrame tx, Action<BusFrame> emit) => seen(tx);
}
