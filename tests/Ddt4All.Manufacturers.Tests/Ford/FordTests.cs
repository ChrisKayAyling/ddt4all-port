using Ddt4All.Comms;
using Ddt4All.Comms.Elm;
using Ddt4All.Comms.Simulation;
using Ddt4All.Core.Ecu;
using Ddt4All.Manufacturers.Ford;
using Ddt4All.Manufacturers.Ford.Coding;
using Ddt4All.Manufacturers.Ford.Live;

namespace Ddt4All.Manufacturers.Tests.Ford;

/// <summary>The simulated Ford behind a software ELM327 that reaches both buses.</summary>
internal sealed class FordCar : IAsyncDisposable
{
    public required FordSimulator Sim { get; init; }
    public required FordProfile Profile { get; init; }
    public required ElmTransport Elm { get; init; }
    public required SimulatedElm Device { get; init; }
    public ModuleBus Bus => ModuleBus.For(Elm);
    public ModuleDiagnostics Diag { get; private init; } = null!;
    public ModuleDefinition this[string key] => Profile.FindModule(key)!;

    public Task<T> OnAsync<T>(string module, Func<ModuleSession, Task<T>> job) => ModuleSession.RunAsync(Elm, this[module], job, patient: true);

    public static async Task<FordCar> ConnectAsync(bool stn = false, bool msWired = true, MsCanAccess access = MsCanAccess.Automatic)
    {
        var sim = FordSimulator.Create();
        if (!msWired) sim.Hs.MsCan = null;
        var (host, device) = SimulatedElm.Create(sim.Hs, stn ? new SimulatedElmOptions { StnId = "STN2120 v5.6.5" } : null);
        var elm = await ElmTransport.ConnectAsync(host, new ElmOptions { Profile = stn ? ElmProfiles.ObdLinkEx : ElmProfiles.Elm327Clone });
        ModuleBus.For(elm).MsCan = access;
        var profile = new FordProfile();
        return new FordCar { Sim = sim, Profile = profile, Elm = elm, Device = device, Diag = new ModuleDiagnostics(profile, elm) };
    }

    public async ValueTask DisposeAsync() { await Elm.DisposeAsync(); await Device.DisposeAsync(); }
}

public class FordModuleTests
{
    [Theory]
    [InlineData("7E0", 0x7E0, false, "7E0")]
    [InlineData("726", 0x726, true, "726")]
    [InlineData("726-HS", 0x726, false, "726-HS")]
    [InlineData("726-MS", 0x726, true, "726")]          // its usual bus: the same module
    [InlineData("7ab", 0x7AB, false, "7AB")]
    [InlineData("7E0-MS", 0x7E0, true, "7E0-MS")]
    public void Keys_name_address_and_bus(string key, int id, bool ms, string canonical)
    {
        var m = FordModules.Find(key)!;
        Assert.Equal((uint)id, m.Bus.TxId);
        Assert.Equal((uint)id + 8, m.Bus.RxId);
        Assert.Equal(ms ? CanSpeed.Kbps125 : CanSpeed.Kbps500, m.Bus.Speed);
        Assert.Equal(canonical, m.Key);
        Assert.Same(m, FordModules.Find(m.Key));
    }

    [Theory]
    [InlineData("123")]
    [InlineData("7F8")]
    [InlineData("zzz")]
    [InlineData("8000")]
    [InlineData("726-XX")]
    [InlineData("726-HS-MS")]
    public void Bad_keys_are_refused(string key) => Assert.Null(FordModules.Find(key));

    [Fact]
    public void Only_the_usual_bus_gets_the_slow_retry()
    {
        var p = new FordProfile();
        Assert.Equal(p.Modules.Count, p.Modules.Select(m => m.Key).Distinct().Count());
        Assert.Equal(8, p.Modules.Count(m => m.IsCore));
        Assert.All(p.Modules.Where(m => m.IsCore), m => Assert.Null(m.SameAs));
        Assert.All(p.Modules.Where(m => m.SameAs is not null), m => Assert.True(p.FindModule(m.SameAs!)!.IsCore));
    }
}

public class FordTests
{
    [Theory]
    [InlineData(false, "ATSPB")]
    [InlineData(true, "STP53")]
    public async Task Scan_finds_the_modules_on_both_buses(bool stn, string msCommand)
    {
        await using var car = await FordCar.ConnectAsync(stn);
        var found = await car.Diag.ScanAsync(car.Profile.QuickScanModules);
        Assert.Equal(["720", "726", "760", "7D0", "7E0", "7E1"], found.Select(f => f.Module.Key).Order());
        Assert.Contains(car.Device.Commands, c => c.Replace(" ", "") == msCommand);
        Assert.Empty(car.Diag.SkippedBuses);
        Assert.Equal("BC3T-14B476-DA", found.Single(f => f.Module.Key == "726").Ident[0xF188]);
    }

    [Fact]
    public async Task Without_access_to_ms_can_nothing_is_sent_there()
    {
        await using var car = await FordCar.ConnectAsync(access: MsCanAccess.None);
        var found = await car.Diag.ScanAsync(car.Profile.QuickScanModules);
        Assert.Equal(["760", "7E0", "7E1"], found.Select(f => f.Module.Key).Order());
        Assert.StartsWith("MS-CAN", Assert.Single(car.Diag.SkippedBuses));
        Assert.DoesNotContain(car.Device.Commands, c => c.Replace(" ", "") == "ATSPB");
        await Assert.ThrowsAsync<BusUnavailableException>(() => car.Diag.ReadDtcsAsync(car["726"]));
    }

    [Fact]
    public async Task A_manual_switch_is_asked_for_once_per_bus()
    {
        await using var car = await FordCar.ConnectAsync(access: MsCanAccess.Manual);
        var asked = new List<bool>();
        car.Bus.AskForSwitch = (ms, _) => { asked.Add(ms); return Task.FromResult(true); };
        Assert.Equal(6, (await car.Diag.ScanAsync(car.Profile.QuickScanModules)).Count);
        Assert.Equal([true], asked);
        await car.Diag.ReadDtcsAsync(car["7E0"]);
        Assert.Equal([true, false], asked);
    }

    [Fact]
    public async Task Declining_the_switch_is_remembered_for_a_while()
    {
        await using var car = await FordCar.ConnectAsync(access: MsCanAccess.Manual);
        int asked = 0;
        car.Bus.AskForSwitch = (_, _) => { asked++; return Task.FromResult(false); };
        Assert.Equal(3, (await car.Diag.ScanAsync(car.Profile.QuickScanModules)).Count);
        await Assert.ThrowsAsync<BusUnavailableException>(() => car.Diag.ReadDtcsAsync(car["726"]));
        Assert.Equal(1, asked);
        await car.Diag.ReadDtcsAsync(car["7E0"]);                // the other bus still works
    }

    [Fact]
    public async Task A_dead_ms_bus_does_not_stop_the_scan()
    {
        await using var car = await FordCar.ConnectAsync(msWired: false);
        Assert.Equal(3, (await car.Diag.ScanAsync(car.Profile.QuickScanModules)).Count);
    }

    [Fact]
    public async Task Vin_faults_and_clearing()
    {
        await using var car = await FordCar.ConnectAsync();
        Assert.Equal(FordSimulator.Vin, await car.Diag.ReadVinAsync());
        var dtc = Assert.Single(await car.Diag.ReadDtcsAsync(car["7E0"]));
        Assert.Equal("P0171-00", car.Profile.FormatDtc(dtc));
        Assert.NotEqual("", car.Profile.DescribeDtc(dtc));
        await car.Diag.ClearDtcsAsync(car["7E0"]);
        Assert.Empty(await car.Diag.ReadDtcsAsync(car["7E0"]));
    }

    [Fact]
    public async Task Engine_values_use_standard_obd()
    {
        await using var car = await FordCar.ConnectAsync();
        var ecu = ModuleEcuFactory.CreateEcu(car.Profile, car["7E0"]);
        var rpm = ecu.Requests.Single(r => r.SentBytes == "010C");
        var frame = await car.OnAsync("7E0", async s => await s.RequestAsync(rpm.GetSentBytesTemplate().ToArray()));
        Assert.True(ecu.GetData(rpm.ReceiveItems[0].Name)!.TryGetNumeric(frame, rpm.ReceiveItems[0], ByteOrder.Big, out var v));
        Assert.InRange(v, 600, 3300);
        Assert.Equal(15, car["7E0"].LiveValues.Count);
    }

    [Fact]
    public async Task Values_of_the_chosen_model_are_read_and_decoded()
    {
        await using var car = await FordCar.ConnectAsync();
        Assert.Empty(car.Profile.SignalsFor(car["726"]));
        car.Profile.SignalSet = PidCatalog.BuiltInSet("obdb-Ford-F-150");
        foreach (var key in new[] { "7E0", "726" })
        {
            var ecu = ModuleEcuFactory.CreateEcu(car.Profile, car[key]);
            var dids = car.Profile.SignalsFor(car[key]).Select(s => $"22{s.Did:X4}").ToHashSet();
            Assert.NotEmpty(dids);
            foreach (var r in ecu.Requests.Where(r => dids.Contains(r.SentBytes)))
            {
                var frame = await car.OnAsync(key, async s => await s.RequestAsync(r.GetSentBytesTemplate().ToArray()));
                Assert.All(r.ReceiveItems, i => Assert.False(string.IsNullOrEmpty(ecu.GetData(i.Name)!.GetDisplayValue(frame, i, ByteOrder.Big)), i.Name));
            }
        }
    }

    [Fact]
    public void Every_model_makes_valid_definitions()
    {
        foreach (var set in PidCatalog.Load())
        {
            var p = new FordProfile { SignalSet = set, IncludeExperimental = true };
            Assert.All(set.Modules.Where(h => h is >= 0x600 and < 0x7F8), h => Assert.Contains(p.QuickScanModules, m => m.Bus.TxId == h));
            foreach (var h in set.Modules)
            {
                if (p.FindModule(h.ToString("X3")) is not { } m) continue;
                var ecu = ModuleEcuFactory.CreateEcu(p, m);
                Assert.Equal(ecu.Data.Count, ecu.Data.Select(d => d.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
                Assert.Equal(ecu.Requests.Count, ecu.Requests.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
                var layout = ModuleEcuFactory.CreateLayout(p, m);
                Assert.Equal(layout.Screens.Count, layout.Screens.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
                foreach (var d in layout.Screens.SelectMany(s => s.Displays))
                    Assert.Contains(ecu.Requests.Single(r => r.Name == d.RequestName).ReceiveItems, i => i.Name == d.DataName);
            }
        }
    }

    [Fact]
    public void Experimental_and_out_of_year_values_are_hidden()
    {
        var set = new PidSet
        {
            Id = "t", Name = "t", Commands =
            [
                Command(1), Command(2, experimental: true), Command(3, from: 2018), Command(4, to: 2015),
            ],
        };
        var p = new FordProfile { SignalSet = set, ModelYear = 2020 };
        var bcm = p.FindModule("726")!;
        Assert.Equal([1, 3], p.SignalsFor(bcm).Select(s => (int)s.Did));
        p.IncludeExperimental = true; p.ModelYear = null;
        Assert.Equal([1, 2, 3, 4], p.SignalsFor(bcm).Select(s => (int)s.Did));
        Assert.Same(bcm, p.FindModule("726"));

        static PidCommand Command(ushort did, bool experimental = false, int? from = null, int? to = null) => new()
        {
            Header = 0x726, Did = did, Experimental = experimental, FromYear = from, ToYear = to,
            Signals = [new PidSignal { Id = "x", Name = "x", Codec = new(0, 8, false, false) }],
        };
    }

    private static string TempDir() => Path.Combine(Path.GetTempPath(), "ford-test-" + Guid.NewGuid().ToString("N"));
    private static readonly byte[] De01 = [0x08, 0x40, 0x82, 0x00, 0x12];

    [Fact]
    public async Task Dry_run_changes_nothing()
    {
        await using var car = await FordCar.ConnectAsync();
        var r = await car.OnAsync("726", s => DidWriter.WriteAsync(s, 0xDE01, [1, 2, 3, 4, 5], new WriteOptions { Backups = new BackupStore(TempDir()) }));
        Assert.False(r.Written);
        Assert.Equal(De01, car.Sim.Modules["BCM"].Dids[0xDE01]);
    }

    [Fact]
    public async Task Writing_backs_up_and_verifies()
    {
        await using var car = await FordCar.ConnectAsync();
        var r = await car.OnAsync("726", s => DidWriter.WriteAsync(s, 0xDE01, [1, 2, 3, 4, 5], new WriteOptions { Commit = true, Backups = new BackupStore(TempDir()) }));
        Assert.True(r.Written);
        Assert.Equal("Written and verified.", r.Message);
        Assert.Equal([1, 2, 3, 4, 5], car.Sim.Modules["BCM"].Dids[0xDE01]);
        var backup = BackupStore.Load(r.BackupPath!);
        Assert.Equal("08 40 82 00 12", backup.Hex);
        Assert.Same(car["726"], backup.Definition);
        Assert.Contains("\"Bus\": 1", await File.ReadAllTextAsync(r.BackupPath!));       // the format of FordDiag
    }

    [Fact]
    public async Task Writing_is_refused_on_low_voltage_wrong_length_and_security()
    {
        await using var car = await FordCar.ConnectAsync();
        var dir = new BackupStore(TempDir());
        Task<WriteResult> Write(string key, int length, double? volts = null) => car.OnAsync(key, s => DidWriter.WriteAsync(s, 0xDE01, new byte[length],
            new WriteOptions { Commit = true, Backups = dir, ReadVoltage = _ => ValueTask.FromResult(volts) }));
        await Assert.ThrowsAsync<WriteRefusedException>(() => Write("726", 5, 11.2));
        await Assert.ThrowsAsync<WriteRefusedException>(() => Write("726", 3));
        car.Sim.Modules["IPC"].Dids[0xDE01] = new byte[2];
        Assert.Contains("0x33", (await Assert.ThrowsAsync<WriteRefusedException>(() => Write("720", 2))).Message);
        Assert.Equal(De01, car.Sim.Modules["BCM"].Dids[0xDE01]);
    }
}
