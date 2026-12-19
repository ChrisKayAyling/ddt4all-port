using System.Globalization;
using Ddt4All.Comms;
using Ddt4All.Comms.Diagnostics;
using Ddt4All.Comms.Simulation;

namespace Ddt4All.Manufacturers.Bmw;

/// <summary>
/// BMW F and G series over D-CAN (OBD pins 6/14, 500 kbit/s), ported from the "BMW Diag" Python tool.
/// The tester sends on 6F1 with the module address as first data byte; module xx answers on 6xx with first byte F1.
/// </summary>
public sealed class BmwProfile : ManufacturerProfile
{
    public override ManufacturerId Id => ManufacturerId.Bmw;
    public override string SettingsId => "bmw";
    public override string Name => "BMW (F / G series)";

    /// <summary>Common addresses; a few differ by model and year, a full scan shows what is really fitted.</summary>
    private static readonly ModuleDefinition[] Known =
    [
        M(0x00, "JBE / Body (older)", "Body"), M(0x01, "ACSM - Airbag", "Body"), M(0x02, "SZL - Steering column", "Body"),
        M(0x0D, "KAFAS - Camera", "Driver assistance"), M(0x0E, "SVT - Servotronic", "Chassis"), M(0x10, "ZGW - Central gateway", "Body"),
        M(0x12, "DME - Engine", "Powertrain"), M(0x13, "DME2 - Engine (2nd)", "Powertrain"), M(0x17, "EKPS - Fuel pump", "Powertrain"),
        M(0x18, "EGS - Transmission", "Powertrain"), M(0x19, "LMV / VTG", "Powertrain"), M(0x1C, "ICM - Chassis mgmt", "Chassis"),
        M(0x20, "RDC - Tyre pressure", "Chassis"), M(0x21, "FRR - Radar / ACC", "Driver assistance"), M(0x22, "HSR - Rear steer", "Chassis"),
        M(0x29, "DSC - Stability", "Chassis"), M(0x2A, "EMF - Parking brake", "Chassis"), M(0x2E, "PDC / PMA - Park", "Driver assistance"),
        M(0x30, "EPS - Power steering", "Chassis"), M(0x31, "EARSH - Active roll", "Chassis"), M(0x35, "TRSVC - Top view", "Driver assistance"),
        M(0x38, "EDC / VDP - Damping", "Chassis"), M(0x3B, "GWS - Gear selector", "Powertrain"), M(0x40, "FEM / BDC - Body", "Body"),
        M(0x41, "DDE / Body 2", "Body"), M(0x44, "LHM - Lights", "Body"), M(0x56, "FZD - Roof", "Body"), M(0x5D, "KAFAS 2", "Driver assistance"),
        M(0x60, "KOMBI - Instruments", "Body"), M(0x61, "Telematics", "Infotainment"), M(0x62, "TCB / ATM - Telematics", "Infotainment"),
        M(0x63, "HU - Head unit", "Infotainment"), M(0x64, "PDC (alt)", "Driver assistance"), M(0x67, "ZBE - iDrive controller", "Infotainment"),
        M(0x6D, "Seat (driver)", "Comfort"), M(0x6E, "Seat (passenger)", "Comfort"), M(0x71, "AHM - Trailer", "Body"),
        M(0x72, "FLA / Lights", "Body"), M(0x73, "CID - Display", "Infotainment"), M(0x76, "AMPT - Amplifier", "Infotainment"),
        M(0x78, "IHKA - Climate", "Comfort"), M(0x7A, "PMA", "Driver assistance"), M(0xA0, "CID (alt)", "Infotainment"),
    ];

    private static ModuleDefinition M(byte address, string name, string category, bool core = true)
    {
        var hex = address.ToString("X2", CultureInfo.InvariantCulture);
        return new ModuleDefinition(ManufacturerId.Bmw, hex, hex, name, category, new EcuAddress
        {
            Name = $"{hex} {name}", TxId = 0x6F1, RxId = 0x600u + address, ExtAddress = address, RxExtAddress = 0xF1,
            PadByte = 0xFF, ResponseTimeoutMs = 800,
        }, core);
    }

    private static ModuleDefinition Find(byte address) =>
        Known.FirstOrDefault(m => m.Bus.ExtAddress == address) ?? M(address, $"ECU 0x{address:X2}", "Other", core: false);

    public override IReadOnlyList<ModuleDefinition> Modules => Known;
    /// <summary>00-7F like the Python tool, plus the known addresses above that.</summary>
    public override IReadOnlyList<ModuleDefinition> FullScanModules { get; } =
        Enumerable.Range(0, 0x80).Select(a => Find((byte)a)).Concat(Known.Where(m => m.Bus.ExtAddress >= 0x80)).ToArray();

    /// <summary>Any module address can be opened, not only the known ones (F1 is the tester itself).</summary>
    public override ModuleDefinition? FindModule(string key) =>
        byte.TryParse(key, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var a) && a < 0xF1 ? Find(a) : null;

    public override IReadOnlyList<string> VinModules { get; } = ["40", "10", "12", "60"];
    /// <summary>The airbag module sits behind the gateway and can miss the scan.</summary>
    public override IReadOnlyList<string> AlwaysReadModules { get; } = ["01"];

    /// <summary>F190 comes from the Python tool; the others are ISO 14229-1 standard identifiers.</summary>
    public override IReadOnlyList<IdentItem> IdentItems { get; } =
    [
        new(0xF190, "VIN"),
        new(0xF18C, "ECU serial number"),
        new(0xF18A, "System supplier", IdentFormat.Hex),
        new(0xF191, "Hardware number"),
        new(0xF187, "Spare part number", InSummary: true),
        new(0xF186, "Active diagnostic session", IdentFormat.Hex),
    ];

    /// <summary>Pending + confirmed, as in the Python tool.</summary>
    public override byte DtcMask => 0x0C;
    public override byte HistoryDtcMask => 0xFF;
    public override int ScanTimeoutMs => 150;

    /// <summary>6-digit hex, as ISTA and BimmerLink show it. BMW's fault texts are not public, so only the user's own file can name codes.</summary>
    public override string FormatDtc(Dtc dtc) => dtc.Raw.ToString("X6", CultureInfo.InvariantCulture);

    public override SimulatedBus CreateSimulatedBus() => BmwSimulator.CreateBus();
}
