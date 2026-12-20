using Ddt4All.Comms.Diagnostics;
using Ddt4All.Core.Ecu;

namespace Ddt4All.Manufacturers.Tests;

public class ProfileTests
{
    private static ManufacturerProfile Vag => ManufacturerRegistry.Get(ManufacturerId.Vag);
    private static ManufacturerProfile Bmw => ManufacturerRegistry.Get(ManufacturerId.Bmw);

    [Fact]
    public void Renault_is_the_default_and_keeps_the_definition_database()
    {
        Assert.Equal(ManufacturerId.Renault, ManufacturerRegistry.Default.Id);
        Assert.True(ManufacturerRegistry.Default.UsesDefinitionDatabase);
        Assert.Same(ManufacturerRegistry.Default, ManufacturerRegistry.FromSettings(null));
        Assert.Same(ManufacturerRegistry.Default, ManufacturerRegistry.FromSettings("trabant"));
        Assert.Same(Vag, ManufacturerRegistry.FromSettings("VAG"));
        Assert.All(ManufacturerRegistry.All, p => Assert.Same(p, ManufacturerRegistry.FromSettings(p.SettingsId)));
    }

    [Theory]
    [InlineData("01", 0x7E0, 0x7E8)]
    [InlineData("02", 0x7E1, 0x7E9)]
    [InlineData("03", 0x713, 0x77D)]
    [InlineData("08", 0x746, 0x7B0)]
    [InlineData("09", 0x70E, 0x778)]
    [InlineData("15", 0x715, 0x77F)]
    [InlineData("17", 0x714, 0x77E)]
    [InlineData("19", 0x710, 0x77A)]
    [InlineData("44", 0x712, 0x77C)]
    [InlineData("5F", 0x773, 0x7DD)]
    public void Vag_modules_use_the_verified_can_ids(string key, int tx, int rx)
    {
        var m = Vag.FindModule(key)!;
        Assert.Equal((uint)tx, m.Bus.TxId);
        Assert.Equal((uint)rx, m.Bus.RxId);
        Assert.True(m.IsCore);
    }

    [Fact]
    public void Vag_table_is_consistent()
    {
        Assert.Equal(Vag.Modules.Count, Vag.Modules.Select(m => m.Key).Distinct().Count());
        Assert.Equal(Vag.Modules.Count, Vag.Modules.Select(m => m.Bus.TxId).Distinct().Count());
        Assert.Equal(Vag.Modules.Count, Vag.Modules.Select(m => m.Bus.RxId).Distinct().Count());
        Assert.Empty(Vag.Modules.Select(m => m.Bus.TxId).Intersect(Vag.Modules.Select(m => m.Bus.RxId)));
        // the rule of the platform: +8 for the 7Ex powertrain units, +0x6A for everything else
        Assert.All(Vag.Modules, m => Assert.Equal(m.Bus.TxId + (m.Bus.TxId >= 0x7E0 ? 8u : 0x6Au), m.Bus.RxId));
    }

    [Fact]
    public void Bmw_modules_use_tester_6F1_and_address_bytes()
    {
        var dme = Bmw.FindModule("12")!;
        Assert.Equal("DME - Engine", dme.Name);
        Assert.Equal(0x6F1u, dme.Bus.TxId);
        Assert.Equal(0x612u, dme.Bus.RxId);
        Assert.Equal((byte)0x12, dme.Bus.ExtAddress);
        Assert.Equal((byte)0xF1, dme.Bus.RxExtAddress);
        Assert.Equal((byte)0xFF, dme.Bus.PadByte);
        Assert.Equal(0x80 + 1, Bmw.FullScanModules.Count);          // 00-7F plus A0
        Assert.Equal("ECU 0x33", Bmw.FindModule("33")!.Name);       // unknown addresses can be opened too
        Assert.Null(Bmw.FindModule("F1"));                          // that is the tester
        Assert.Null(Bmw.FindModule("xyz"));
    }

    [Fact]
    public void Hrefs_resolve_to_their_module()
    {
        foreach (var m in Vag.Modules.Concat(Bmw.Modules).Concat(ManufacturerRegistry.Get(ManufacturerId.Ford).FullScanModules))
        {
            Assert.True(ManufacturerRegistry.TryGetModule(m.Href, out var p, out var found));
            Assert.Equal(m.Manufacturer, p.Id);
            Assert.Same(m, found);
        }
        Assert.False(ManufacturerRegistry.TryGetModule("rich_ecu.json", out _, out _));
        Assert.False(ManufacturerRegistry.TryGetModule("vag:ZZ", out _, out _));
        Assert.False(ManufacturerRegistry.TryGetModule("renault:01", out _, out _));
        Assert.False(ManufacturerRegistry.TryGetModule(null, out _, out _));
    }

    [Fact]
    public void Vag_codes_are_described_with_their_failure_type()
    {
        Assert.Equal("P0299-00", Vag.FormatDtc(new Dtc(0x029900, 3, 0x2F)));
        Assert.Equal("Turbocharger underboost condition", Vag.DescribeDtc(new Dtc(0x029900, 3, 0x2F)));
        Assert.Equal("Mass air flow circuit - circuit open", Vag.DescribeDtc(new Dtc(0x010013, 3, 0x08)));
        Assert.Equal(DtcDescriptions.FailureType(0x13), Vag.DescribeDtc(new Dtc(0x9B1213, 3, 0x08)));  // maker specific: only the kind of fault
    }

    [Fact]
    public void Bmw_codes_are_hex_and_the_user_file_names_them()
    {
        var dtc = new Dtc(0x480A14, 3, 0x09);
        Assert.Equal("480A14", Bmw.FormatDtc(dtc));
        Assert.Equal("", Bmw.DescribeDtc(dtc));
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{ "_comment": "x", "480a14": "DSC: my own text", "bad": 5 }""");
            var p = new Manufacturers.Bmw.BmwProfile { UserDescriptionsPath = file };
            Assert.Equal("DSC: my own text", p.DescribeDtc(dtc));
            File.WriteAllText(file, "{ not json");
            p.UserDescriptionsPath = file;
            Assert.Equal("", p.DescribeDtc(dtc));                           // a broken file must not break fault reading
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Generated_definitions_only_read()
    {
        byte[] readOnly = [0x01, 0x10, 0x19, 0x22, 0x3E];
        foreach (var p in ManufacturerRegistry.All.Where(p => !p.UsesDefinitionDatabase))
            foreach (var m in p.Modules)
            {
                var ecu = ModuleEcuFactory.CreateEcu(p, m);
                Assert.All(ecu.Requests, r => Assert.Contains(r.GetSentBytesTemplate()[0], readOnly));
                foreach (var d in ModuleEcuFactory.CreateLayout(p, m).Screens.SelectMany(s => s.Displays))
                {
                    var req = ecu.Requests.Single(r => r.Name == d.RequestName);
                    Assert.Contains(req.ReceiveItems, i => i.Name == d.DataName);
                }
            }
    }

    [Fact]
    public void Generated_definitions_decode_text_and_numbers()
    {
        var ecu = ModuleEcuFactory.CreateEcu(Vag, Vag.FindModule("01")!);
        string? Show(string name, string hex)
        {
            var item = ecu.Requests.SelectMany(r => r.ReceiveItems).First(i => i.Name == name);
            return ecu.GetData(name)!.GetDisplayValue(Comms.Hex.Parse(hex), item, ByteOrder.Big);
        }
        Assert.Equal("04E906", Show("Spare part number", "62F187 30344539303620 00"));
        Assert.Null(Show("Spare part number", "62F187"));
        Assert.Equal("01 10", Show("Coding", "620600 0110"));
        Assert.Equal("2400", Show("Engine speed", "62F40C 2580"));
        Assert.Equal("91", Show("Coolant temperature", "62F405 83"));
        Assert.Equal("14.08", Show("Control module voltage", "62F442 3700"));
        // the definition and the freeze frame decoder must agree on the scaling
        foreach (var v in ObdValues.All)
        {
            uint raw = v.Bytes == 1 ? 0x55u : 0x1234u;
            var frame = Comms.Hex.Parse($"62{v.Did:X4}" + (v.Bytes == 1 ? "55" : "1234"));
            var item = ecu.Requests.SelectMany(r => r.ReceiveItems).First(i => i.Name == v.Name);
            Assert.True(ecu.GetData(v.Name)!.TryGetNumeric(frame, item, ByteOrder.Big, out var n));
            Assert.Equal(v.Scale(raw), n, 6);
        }
    }
}
