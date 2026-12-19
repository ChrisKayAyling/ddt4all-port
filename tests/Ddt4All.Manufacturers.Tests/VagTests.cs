using Ddt4All.Comms;
using Ddt4All.Comms.Simulation;
using Ddt4All.Manufacturers.Vag;

namespace Ddt4All.Manufacturers.Tests;

public class VagTests
{
    private static Task<Car> ConnectAsync() => Car.ConnectAsync(ManufacturerId.Vag);

    [Fact]
    public async Task Scan_finds_the_fitted_modules_with_their_part_numbers()
    {
        await using var car = await ConnectAsync();
        var live = new List<string>();
        var found = await car.Diag.ScanAsync(car.Profile.FullScanModules, onFound: f => live.Add(f.Module.Key));
        Assert.Equal(["01", "02", "03", "08", "09", "15", "17", "19", "42", "44", "52", "5F"], found.Select(f => f.Module.Key));
        Assert.Equal(found.Select(f => f.Module.Key), live);
        var engine = found[0].Ident;
        Assert.Equal("04E 000 000 A", engine[0xF187]);
        Assert.Equal("0001", engine[0xF189]);
        Assert.Equal("1.4l TSI SIM", engine[0xF197]);
    }

    [Fact]
    public async Task Vin_and_identification_are_read()
    {
        await using var car = await ConnectAsync();
        Assert.Equal(VagSimulator.Vin, await car.Diag.ReadVinAsync());
        var ident = await car.Diag.ReadIdentAsync(car["09"]);
        Assert.Equal("SIM-09-0001", ident[0xF18C]);
        Assert.Equal("EV_BCMSIM", ident[0xF19E]);
        Assert.Equal("00 00 08 00 20 44 00 00 01 10", ident[0x0600]);
        Assert.False(ident.ContainsKey(0xF1AD));        // not supported by this module: skipped, not an error
    }

    [Fact]
    public async Task Frames_are_padded_to_eight_bytes_with_55()
    {
        var sent = new List<string>();
        var bus = VagSimulator.CreateBus();
        bus.Add(new Spy(f => sent.Add($"{f.Id:X3}:{Hex.ToString(f.Data)}")));
        await using var car = await Car.ConnectAsync(ManufacturerId.Vag, bus);
        await car.Diag.ReadDtcsAsync(car["01"]);
        Assert.Contains("7E0:031902AF55555555", sent);
        Assert.All(sent, s => Assert.Equal("7E0:".Length + 16, s.Length));
    }

    [Fact]
    public async Task Vin_falls_back_to_the_next_module()
    {
        await using var car = await ConnectAsync();
        car.Ecu("01").Offline = true;
        Assert.Equal(VagSimulator.Vin, await car.Diag.ReadVinAsync());
    }

    [Fact]
    public async Task Faults_are_read_and_cleared()
    {
        await using var car = await ConnectAsync();
        var dtcs = await car.Diag.ReadDtcsAsync(car["01"]);
        Assert.Equal(["P0299-00", "P0171-00", "P2015-00"], dtcs.Select(car.Profile.FormatDtc));
        Assert.Equal("19 02 AF", Hex.ToString(car.Ecu("01").Script.Received[^1], spaced: true));
        await car.Diag.ClearDtcsAsync(car["01"]);
        Assert.Contains(car.Ecu("01").Script.Received, r => Hex.ToString(r) == "14FFFFFF");
        Assert.Empty(await car.Diag.ReadDtcsAsync(car["01"]));
        Assert.NotEmpty(await car.Diag.ReadDtcsAsync(car["15"]));      // other modules are left alone
    }

    [Fact]
    public async Task Clear_waits_for_a_module_that_answers_response_pending()
    {
        await using var car = await ConnectAsync();
        await car.Diag.ClearDtcsAsync(car["15"]);
        Assert.Empty(await car.Diag.ReadDtcsAsync(car["15"]));
    }

    [Fact]
    public async Task Clear_retries_in_the_extended_session_and_returns_to_the_default_one()
    {
        await using var car = await ConnectAsync();
        await car.Diag.ClearDtcsAsync(car["52"]);
        Assert.Equal(["14FFFFFF", "1003", "14FFFFFF", "1001"], car.Ecu("52").Script.Received.Select(r => Hex.ToString(r)));
        Assert.Empty(await car.Diag.ReadDtcsAsync(car["52"]));
    }

    [Fact]
    public async Task Clear_reports_a_final_refusal()
    {
        var bus = new SimulatedBus();
        var script = new EcuScript().On("10", "500100320 1F4".Replace(" ", "")).Negative("14", 0x22);
        bus.Add(new FakeCanEcu("stubborn", 0x7E0, 0x7E8, script));
        await using var car = await Car.ConnectAsync(ManufacturerId.Vag, bus);
        var ex = await Assert.ThrowsAsync<NegativeResponseException>(() => car.Diag.ClearDtcsAsync(car["01"]));
        Assert.Equal(0x22, ex.Code);
        Assert.Equal("1001", Hex.ToString(script.Received[^1]));        // still put back into the default session
    }

    [Fact]
    public async Task Freeze_frame_is_decoded()
    {
        await using var car = await ConnectAsync();
        var dtc = (await car.Diag.ReadDtcsAsync(car["01"]))[0];
        var frame = await car.Diag.ReadFreezeFrameAsync(car["01"], dtc);
        Assert.Equal(["Engine speed: 2400 rpm", "Vehicle speed: 87 km/h", "Coolant temperature: 91 °C", "Control module voltage: 14.08 V", "Extended data: 01 03"], frame.Lines);
        var airbag = (await car.Diag.ReadDtcsAsync(car["15"]))[0];
        Assert.True((await car.Diag.ReadFreezeFrameAsync(car["15"], airbag)).IsEmpty);
    }

    [Fact]
    public void Freeze_frame_with_unknown_data_is_shown_as_hex()
    {
        var lines = new List<string>();
        ModuleDiagnostics.DecodeSnapshot(Hex.Parse("5904029900 2F 01 02 F40D 57 1234 AABB"), lines);
        Assert.Equal(["Vehicle speed: 87 km/h", "Record 1: 12 34 AA BB"], lines);
        lines.Clear();
        ModuleDiagnostics.DecodeSnapshot(Hex.Parse("5904029900 2F 01 02 F40C 25"), lines);       // truncated
        Assert.Equal(["Record 1: F4 0C 25"], lines);
    }

    [Fact]
    public async Task Bound_views_never_mix_up_modules()
    {
        await using var car = await ConnectAsync();
        var bus = ModuleBus.For(car.Elm);
        Assert.Same(bus, ModuleBus.For(car.Elm));
        var engine = bus.Bind(car["01"].Bus);
        var gateway = bus.Bind(car["19"].Bus);
        Assert.Same(bus, ModuleBus.For(engine));
        async Task<string> Serial(IAddressableTransport t) => System.Text.Encoding.ASCII.GetString((await t.RequestAsync(Hex.Parse("22F18C")))[3..]);
        var tasks = Enumerable.Range(0, 20).Select(i => Serial(i % 2 == 0 ? engine : gateway)).ToArray();
        var serials = await Task.WhenAll(tasks);
        for (int i = 0; i < serials.Length; i++) Assert.Equal(i % 2 == 0 ? "SIM-01-0001" : "SIM-19-0001", serials[i]);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await engine.ConnectEcuAsync(car["19"].Bus));
    }

    [Fact]
    public async Task Scan_of_an_empty_bus_finds_nothing_and_can_be_cancelled()
    {
        await using var car = await Car.ConnectAsync(ManufacturerId.Vag, new SimulatedBus().Add(new FakeCanEcu("other", 0x123, 0x124, new EcuScript())));
        Assert.Empty(await car.Diag.ScanAsync(car.Profile.Modules.Where(m => m.IsCore).ToArray()));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => car.Diag.ScanAsync(car.Profile.Modules, ct: cts.Token));
    }
}
