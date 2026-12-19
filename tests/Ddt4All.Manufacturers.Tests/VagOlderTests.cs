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
        Assert.Equal(["P0420 (16804)", "P0299 (16683)"], engine.Select(d => car.Profile.FormatDtc(car["tp01"], d)));
        Assert.NotEqual("", car.Profile.DescribeDtc(car["tp01"], engine[0]));
        Assert.True(Kwp.IsPresent(engine[0].Status));
        Assert.False(Kwp.IsPresent(engine[1].Status));
        var abs = Assert.Single(await car.Diag.ReadDtcsAsync(car["tp03"]));
        Assert.Equal("00283 (011B)", car.Profile.FormatDtc(car["tp03"], abs));
        Assert.Equal("Wheel speed sensor, front left (G47) - no signal or communication", car.Profile.DescribeDtc(car["tp03"], abs));
        Assert.Equal("", car.Profile.DescribeDtc(car["tp03"], new Dtc(278, 2, 0x60)));      // unknown number: not the text of P0116
        Assert.Empty(await car.Diag.ReadDtcsAsync(car["kwp02"]));
        Assert.Empty(await car.Diag.ReadDtcsAsync(car["08"]));                  // back to UDS
    }

    [Fact]
    public async Task Clearing_empties_only_the_chosen_unit_and_is_sent_once()
    {
        await using var car = await ConnectAsync();
        Assert.NotEmpty(await car.Diag.ReadDtcsAsync(car["tp01"]));
        await car.Diag.ClearDtcsAsync(car["tp01"]);
        Assert.Empty(await car.Diag.ReadDtcsAsync(car["tp01"]));
        Assert.NotEmpty(await car.Diag.ReadDtcsAsync(car["tp03"]));
        var clears = car.Bus.Ecus.OfType<FakeVwTpEcu>().SelectMany(e => e.Script.Received).Where(r => r[0] == 0x14);
        Assert.Equal("14FF00", Convert.ToHexString(Assert.Single(clears)));
        await car.Diag.ClearDtcsAsync(car["kwp02"]);                            // the gearbox on ISO-TP
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Refused_clear_is_repeated_in_the_diagnostic_session_and_then_reported(bool sessionHelps)
    {
        bool session = false;
        var script = new EcuScript().On("1089", _ => { session = sessionHelps; return [EcuReply.Of("5089")]; })
            .On("14FF00", _ => [EcuReply.Of(session ? "54FF00" : "7F1422")]);
        await using var car = await Car.ConnectAsync(ManufacturerId.Vag, new SimulatedBus().Add(new FakeCanEcu("engine", 0x7E0, 0x7E8, script)));
        var clear = car.Diag.ClearDtcsAsync(car["kwp01"]);
        if (sessionHelps) await clear;
        else await Assert.ThrowsAsync<NegativeResponseException>(() => clear);
        Assert.Equal(2, script.Received.Count(r => r[0] == 0x14));
    }

    [Theory, InlineData(16804u, "P0420"), InlineData(17978u, "P1570")]
    public void P_codes(uint raw, string text)
    {
        var p = Kwp.ToPCode(new Dtc(raw, 2, 0))!.Value;
        Assert.Equal(text, p.Text);
        Assert.Equal(raw, Kwp.FromPCode(p).Raw);
        Assert.Null(Kwp.ToPCode(new Dtc(1314, 2, 0)));                          // VW's own number, also in an engine unit
    }

    [Fact]
    public void Texts_come_from_all_tables_and_the_users_file_wins()
    {
        var p = new VagProfile();
        ModuleDefinition engine = p.FindModule("tp01")!, abs = p.FindModule("tp03")!;
        Assert.Equal("Wheel speed sensor, rear right (G44)", p.DescribeDtc(abs, new Dtc(287, 2, 0x60)));
        Assert.StartsWith("Engine control unit", p.DescribeDtc(engine, new Dtc(1314, 2, 0x60)));
        Assert.NotEqual("", p.DescribeDtc(engine, new Dtc(17978, 2, 0x60)));    // P1570
        Assert.NotEqual("", p.DescribeDtc(new Dtc(0x202100, 3, 0x08)));         // generic P2021
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{ "00287": "my text" }""");
            p.UserDescriptionsPath = file;
            Assert.Equal("my text - open circuit", p.DescribeDtc(abs, new Dtc(287, 2, 0x6B)));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task Abs_wheel_speeds_are_read_from_measuring_block_001()
    {
        await using var car = await ConnectAsync();
        var ecu = ModuleEcuFactory.CreateEcu(car.Profile, car["tp03"]);
        var request = ecu.Requests.Single(r => r.SentBytes == "2101");
        Assert.Equal(["Wheel speed front left", "Wheel speed front right", "Wheel speed rear left", "Wheel speed rear right"], request.ReceiveItems.Select(i => i.Name));
        double top = 0;
        for (int n = 0; n < 30; n++)
        {
            var reply = await car.AskAsync(car["tp03"], [0x21, 0x01]);
            foreach (var item in request.ReceiveItems)
            {
                var data = ecu.GetData(item.Name)!;
                Assert.True(data.TryGetNumeric(reply, item, ecu.Endianness, out var v));
                Assert.EndsWith(" km/h", data.GetDisplayValue(reply, item, ecu.Endianness));
                top = Math.Max(top, v);
            }
        }
        Assert.InRange(top, 30, 55);
    }

    [Fact]
    public async Task Newer_abs_has_wheel_speeds_too()
    {
        await using var car = await Car.ConnectAsync(ManufacturerId.Vag, VagSimulator.CreateBus());
        var ecu = ModuleEcuFactory.CreateEcu(car.Profile, car["03"]);
        var all = ecu.Requests.Single(r => r.SentBytes == "2203E8");            // one record, four values
        Assert.Equal([4, 6, 8, 10], all.ReceiveItems.Select(i => i.FirstByte));
        var request = ecu.Requests.Single(r => r.SentBytes == "221800");
        for (int n = 0; n < 20; n++) await car.AskAsync(car["03"], [0x22, 0x18, 0x00]);
        var reply = await car.AskAsync(car["03"], [0x22, 0x18, 0x00]);
        Assert.True(ecu.GetData("Wheel speed front left")!.TryGetNumeric(reply, request.ReceiveItems[0], ecu.Endianness, out var v));
        Assert.InRange(v, 10, 55);
    }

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
