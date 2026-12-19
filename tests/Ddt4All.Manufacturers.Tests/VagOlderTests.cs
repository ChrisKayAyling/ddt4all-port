using Ddt4All.Comms;
using Ddt4All.Comms.Diagnostics;
using Ddt4All.Comms.Simulation;
using Ddt4All.Manufacturers.Vag;

namespace Ddt4All.Manufacturers.Tests;

public class VagOlderTests
{
    private static Task<Car> ConnectAsync() => Car.ConnectAsync(ManufacturerId.Vag, VagSimulator.CreateOlderBus());
    private static ModuleDefinition[] Quick(Car car) => car.Profile.Modules.Where(m => m.IsCore).ToArray();

    [Fact]
    public async Task Quick_scan_finds_engine_abs_and_gearbox_of_an_older_car()
    {
        await using var car = await ConnectAsync();
        var found = await car.Diag.ScanAsync(Quick(car), older: null);
        Assert.Equal(["08", "42", "kwp02", "tp01", "tp03", "tp1F", "tp2A"], found.Select(f => f.Module.Key));
        var engine = found.Single(f => f.Module.Key == "tp01");
        Assert.Equal("TP 01 Engine electronics", engine.Module.DisplayName);
        Assert.Equal("03L000000A", engine.Ident[0xF187]);
        Assert.Equal("1001", engine.Ident[0xF189]);
        Assert.Equal("R4 2,0L SIM", engine.Ident[0xF197]);
        Assert.Equal("TP 2A Towbar SIM", found[^1].Module.DisplayName);        // unknown address: the unit's own name
        Assert.All(car.Bus.Ecus.OfType<FakeVwTpEcu>(), e => Assert.Empty(e.Violations));
    }

    [Fact]
    public async Task Newer_car_is_not_asked_for_older_units()
    {
        var setups = 0;
        var bus = VagSimulator.CreateBus().Add(new Spy(f => { if (f.Id == 0x200) setups++; }));
        await using var car = await Car.ConnectAsync(ManufacturerId.Vag, bus);
        await car.Diag.ScanAsync(Quick(car), older: null);
        Assert.Equal(0, setups);
    }

    [Fact]
    public async Task Faults_are_read_with_the_numbering_of_the_unit()
    {
        await using var car = await ConnectAsync();
        var engine = await car.Diag.ReadDtcsAsync(car["tp01"]);
        Assert.Equal(["P0420 (16804)", "P0299 (00665)"], engine.Select(d => car.Profile.FormatDtc(car["tp01"], d)));
        Assert.NotEqual("", car.Profile.DescribeDtc(car["tp01"], engine[0]));
        Assert.True(Kwp.IsPresent(engine[0].Status));
        Assert.False(Kwp.IsPresent(engine[1].Status));
        var abs = Assert.Single(await car.Diag.ReadDtcsAsync(car["tp03"]));
        Assert.Equal("00278 (0116)", car.Profile.FormatDtc(car["tp03"], abs));
        Assert.Equal("", car.Profile.DescribeDtc(car["tp03"], abs));            // not the text of P0116
        Assert.Empty(await car.Diag.ReadDtcsAsync(car["kwp02"]));
        Assert.Empty(await car.Diag.ReadDtcsAsync(car["08"]));                  // back to UDS
    }

    [Fact]
    public async Task Clearing_is_switched_off_and_sends_nothing()
    {
        await using var car = await ConnectAsync();
        foreach (var key in new[] { "tp01", "kwp02" })
            await Assert.ThrowsAsync<NotSupportedException>(async () => await car.Diag.ClearDtcsAsync(car[key]));
        Assert.All(car.Bus.Ecus.OfType<FakeVwTpEcu>(), e => Assert.DoesNotContain(e.Script.Received, r => r[0] == 0x14));
    }

    [Theory, InlineData(16804u, "P0420"), InlineData(17978u, "P1570"), InlineData(0x0299u, "P0299")]
    public void P_codes(uint raw, string text) => Assert.Equal(text, Kwp.ToPCode(new Dtc(raw, 2, 0))!.Value.Text);

    [Fact]
    public void Generated_definition_only_reads()
    {
        var m = ManufacturerRegistry.Get(ManufacturerId.Vag).FindModule("TP01")!;
        var p = ManufacturerRegistry.Get(ManufacturerId.Vag);
        var ecu = ModuleEcuFactory.CreateEcu(p, m);
        Assert.All(ecu.Requests, r => Assert.True(r.SentBytes.StartsWith("1A") || r.SentBytes.StartsWith("21")));
        Assert.All(ModuleEcuFactory.CreateLayout(p, m).Screens.SelectMany(s => s.Displays), d => Assert.Contains(ecu.Requests, r => r.Name == d.RequestName));
    }
}
