using Ddt4All.Comms;
using Ddt4All.Comms.Simulation;
using Ddt4All.Manufacturers.Bmw;

namespace Ddt4All.Manufacturers.Tests;

/// <summary>Same car and expectations as the simulator of the Python tool.</summary>
public class BmwTests
{
    private static Task<Car> ConnectAsync() => Car.ConnectAsync(ManufacturerId.Bmw);

    [Fact]
    public async Task Full_scan_finds_all_modules_and_retries_the_slow_airbag()
    {
        await using var car = await ConnectAsync();
        var found = await car.Diag.ScanAsync(car.Profile.FullScanModules);
        Assert.Equal(["01", "10", "12", "18", "29", "30", "40", "60", "63", "78"], found.Select(f => f.Module.Key));
    }

    [Fact]
    public async Task Vin_comes_from_the_body_controller()
    {
        await using var car = await ConnectAsync();
        Assert.Equal(BmwSimulator.Vin, await car.Diag.ReadVinAsync());
        car.Ecu("40").Offline = true;
        Assert.Equal(BmwSimulator.Vin, await car.Diag.ReadVinAsync());      // gateway
    }

    [Fact]
    public async Task Faults_use_mask_0C_and_history_mask_FF()
    {
        await using var car = await ConnectAsync();
        var normal = await car.Diag.ReadDtcsAsync(car["12"]);
        Assert.Equal(["120308", "1F2D00", "2A8D00", "213601"], normal.Select(car.Profile.FormatDtc));
        Assert.Equal("19020C", Hex.ToString(car.Ecu("12").Script.Received[^1]));
        var history = await car.Diag.ReadDtcsAsync(car["12"], includeHistory: true);
        Assert.Equal(5, history.Count);
        Assert.Equal("1902FF", Hex.ToString(car.Ecu("12").Script.Received[^1]));
    }

    [Fact]
    public async Task Stability_control_refuses_first_and_its_fault_comes_back()
    {
        await using var car = await ConnectAsync();
        await car.Diag.ClearDtcsAsync(car["29"]);
        Assert.Equal(["14FFFFFF", "1003", "14FFFFFF", "1001"], car.Ecu("29").Script.Received.Select(r => Hex.ToString(r)));
        Assert.Equal("480A14", car.Profile.FormatDtc(Assert.Single(await car.Diag.ReadDtcsAsync(car["29"]))));
    }

    [Fact]
    public async Task Airbag_clear_waits_for_the_pending_answer()
    {
        await using var car = await ConnectAsync();
        Assert.Single(await car.Diag.ReadDtcsAsync(car["01"]));
        await car.Diag.ClearDtcsAsync(car["01"]);
        Assert.Empty(await car.Diag.ReadDtcsAsync(car["01"]));
    }

    [Fact]
    public async Task Frames_on_the_wire_have_the_bmw_layout()
    {
        var sent = new List<string>();
        var bus = BmwSimulator.CreateBus();
        bus.Add(new Spy(f => sent.Add($"{f.Id:X3}:{Hex.ToString(f.Data)}")));
        await using var car = await Car.ConnectAsync(ManufacturerId.Bmw, bus);
        await car.Diag.ReadDtcsAsync(car["12"]);
        Assert.Contains("6F1:120319020CFFFFFF", sent);                                  // address, length, request, FF padding
        Assert.Contains(sent, s => s.StartsWith("6F1:1230") && s.EndsWith("FFFFFFFF"));  // flow control to the same module, padded
        Assert.All(sent, s => Assert.Equal("6F1:".Length + 16, s.Length));
    }

    [Fact]
    public async Task Frames_for_another_tester_are_ignored()
    {
        var bus = new SimulatedBus();
        bus.Add(new FakeCanEcu("wrong", 0x6F1, 0x612, new EcuScript().On("22F190", "62F190AA"), extAddress: 0x12) { ResponseExtAddress = 0xF4 });
        bus.Add(new FakeCanEcu("right", 0x6F1, 0x612, new EcuScript().On("22F190", "62F19055"), extAddress: 0x12) { ResponseExtAddress = 0xF1 });
        await using var car = await Car.ConnectAsync(ManufacturerId.Bmw, bus);
        await car.Elm.ConnectEcuAsync(car["12"].Bus);
        Assert.Equal("62F19055", Hex.ToString(await car.Elm.RequestAsync(Hex.Parse("22F190"))));
    }

    [Fact]
    public async Task Long_requests_and_answers_are_segmented()
    {
        var bus = new SimulatedBus();
        var payload = Enumerable.Range(0, 60).Select(i => (byte)i).ToArray();
        var script = new EcuScript().On("2E", "6E1234").On("22", r => [new EcuReply([0x62, r[1], r[2], .. payload])]);
        bus.Add(new FakeCanEcu("x", 0x6F1, 0x612, script, extAddress: 0x12) { ResponseExtAddress = 0xF1, BlockSize = 3 });
        await using var car = await Car.ConnectAsync(ManufacturerId.Bmw, bus);
        var t = ModuleBus.For(car.Elm).Bind(car["12"].Bus);
        Assert.Equal(payload, (await t.RequestAsync(Hex.Parse("221234")))[3..]);
        byte[] longRequest = [0x2E, 0x12, 0x34, .. payload];
        Assert.Equal("6E1234", Hex.ToString(await t.RequestAsync(longRequest)));
        Assert.Equal(longRequest, script.Received[^1]);
    }
}
