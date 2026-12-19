using Ddt4All.Comms;
using Ddt4All.Comms.Diagnostics;
using Ddt4All.Comms.Simulation;

namespace Ddt4All.Manufacturers.Vag;

/// <summary>
/// Volkswagen group (VW, Audi, Skoda, Seat/Cupra): UDS on CAN, 500 kbit/s, 11-bit identifiers through the OBD gateway.
/// <para>CAN ids: the ODIS-derived list github.com/ConnorHowell/vag-uds-ids, cross-checked for the common units with opendbc (commaai),
/// VW_Flash (bri3d) and the OVMS e-Up module; C6 comes from OVMS only. That list names the units but has no two-digit addresses: those follow
/// the usual VCDS/ODIS numbering. Body and chassis units answer on request + 0x6A, the 7Ex powertrain units on request + 8.</para>
/// <para>Frames are padded to 8 bytes with 55, as VW_Flash does.</para>
/// <para>Units from before UDS (KWP2000 over TP2.0 or ISO-TP): see <see cref="VagOlder"/>. Not covered: K-line, and 29-bit addressing (MEB and newer).</para>
/// </summary>
public sealed class VagProfile : ManufacturerProfile
{
    public override ManufacturerId Id => ManufacturerId.Vag;
    public override string SettingsId => "vag";
    public override string Name => "VW / Audi / Skoda / Seat";

    private static readonly LiveValue[] Vehicle = ObdValues.All.Where(v => v.Did is 0xF40D or 0xF442).ToArray();

    private static readonly ModuleDefinition[] Table =
    [
        M("01", "Engine electronics", "Powertrain", 0x7E0, 0x7E8, core: true, live: ObdValues.All),
        M("02", "Transmission electronics", "Powertrain", 0x7E1, 0x7E9, core: true, live: [.. Vehicle, .. VagLiveValues.Gearbox]),
        M("03", "ABS brakes", "Chassis", 0x713, 0x77D, core: true, live: VagLiveValues.Abs),
        M("05", "Access / start authorisation", "Body", 0x732, 0x79C),
        M("06", "Seat memory, passenger side", "Comfort", 0x74D, 0x7B7),
        M("08", "Climate control", "Comfort", 0x746, 0x7B0, core: true, live: VagLiveValues.Climate),
        M("09", "Central electronics", "Body", 0x70E, 0x778, core: true),
        M("0E", "Media player 1", "Infotainment", 0x770, 0x7DA),
        M("10", "Parking aid / park assist", "Driver assistance", 0x70A, 0x774, core: true),
        M("11", "Engine electronics 2", "Powertrain", 0x7E2, 0x7EA, live: ObdValues.All),
        M("13", "Adaptive cruise control", "Driver assistance", 0x757, 0x7C1),
        M("14", "Wheel damper electronics", "Chassis", 0x772, 0x7DC),
        M("15", "Airbag", "Body", 0x715, 0x77F, core: true),
        M("16", "Steering column electronics", "Body", 0x70C, 0x776, core: true),
        M("17", "Instrument cluster", "Body", 0x714, 0x77E, core: true, live: VagLiveValues.Cluster),
        M("18", "Auxiliary / parking heater", "Comfort", 0x76A, 0x7D4),
        M("19", "CAN gateway", "Body", 0x710, 0x77A, core: true, live: VagLiveValues.Gateway),
        M("1B", "Active steering", "Chassis", 0x716, 0x780),
        M("1C", "Position sensing", "Infotainment", 0x750, 0x7BA),
        M("20", "High beam assist", "Driver assistance", 0x730, 0x79A),
        M("20-2", "High beam assist (alternative id)", "Driver assistance", 0x748, 0x7B2),
        M("22", "All-wheel drive", "Powertrain", 0x70F, 0x779, live: VagLiveValues.AllWheelDrive),
        M("22-2", "All-wheel drive (alternative id)", "Powertrain", 0x71D, 0x787),
        M("25", "Immobiliser", "Body", 0x711, 0x77B),
        M("26", "Electric roof", "Body", 0x72D, 0x797),
        M("28", "Rear climate control", "Comfort", 0x71A, 0x784),
        M("2B", "Steering column lock", "Body", 0x731, 0x79B),
        M("34", "Level control", "Chassis", 0x755, 0x7BF),
        M("36", "Seat memory, driver side", "Comfort", 0x74C, 0x7B6),
        M("37", "Navigation", "Infotainment", 0x76C, 0x7D6),
        M("3C", "Lane change assist", "Driver assistance", 0x74E, 0x7B8),
        M("42", "Door electronics, driver side", "Body", 0x74A, 0x7B4, core: true),
        M("44", "Steering assist", "Chassis", 0x712, 0x77C, core: true, live: VagLiveValues.Steering),
        M("46", "Central module, comfort system", "Comfort", 0x70D, 0x777),
        M("47", "Sound system", "Infotainment", 0x76F, 0x7D9),
        M("51", "Electric drive", "Powertrain", 0x7E6, 0x7EE, live: Vehicle),
        M("52", "Door electronics, passenger side", "Body", 0x74B, 0x7B5, core: true),
        M("53", "Parking brake", "Chassis", 0x752, 0x7BC),
        M("55", "Headlight range control", "Body", 0x754, 0x7BE),
        M("56", "Radio", "Infotainment", 0x718, 0x782),
        M("57", "TV tuner", "Infotainment", 0x76D, 0x7D7),
        M("5F", "Information electronics", "Infotainment", 0x773, 0x7DD, core: true),
        M("61", "Battery regulation", "Powertrain", 0x728, 0x792),
        M("62", "Door electronics, rear left", "Body", 0x73E, 0x7A8),
        M("65", "Tyre pressure monitoring", "Chassis", 0x70B, 0x775),
        M("69", "Trailer function", "Body", 0x747, 0x7B1),
        M("6C", "Rear view camera", "Driver assistance", 0x769, 0x7D3),
        M("6D", "Boot lid electronics", "Body", 0x723, 0x78D),
        M("72", "Door electronics, rear right", "Body", 0x73F, 0x7A9),
        M("75", "Telematics", "Infotainment", 0x767, 0x7D1),
        M("77", "Telephone", "Infotainment", 0x76B, 0x7D5),
        M("81", "Gear shift control", "Powertrain", 0x753, 0x7BD),
        M("82", "Head-up display", "Infotainment", 0x71B, 0x785),
        M("84", "Night vision", "Driver assistance", 0x727, 0x791),
        M("8B", "Adaptive cruise control 2", "Driver assistance", 0x756, 0x7C0),
        M("8C", "Hybrid / traction battery management", "Powertrain", 0x7E5, 0x7ED),
        M("A5", "Front sensors driver assistance", "Driver assistance", 0x74F, 0x7B9),
        M("A9", "Structure-borne sound actuator", "Comfort", 0x71C, 0x786),
        M("AD", "Brake system sensors", "Chassis", 0x762, 0x7CC),
        M("BD", "High-voltage charge management", "Powertrain", 0x765, 0x7CF),
        M("C6", "High-voltage charger", "Powertrain", 0x744, 0x7AE),
    ];

    private static ModuleDefinition M(string key, string name, string category, uint tx, uint rx, bool core = false, IReadOnlyList<LiveValue>? live = null)
    {
        var bus = new EcuAddress { Name = $"{key} {name}", TxId = tx, RxId = rx, PadByte = 0x55, ResponseTimeoutMs = 800 };
        return new ModuleDefinition(ManufacturerId.Vag, key, key[..2], name, category, bus, core) { LiveValues = live ?? [] };
    }

    public override IReadOnlyList<ModuleDefinition> Modules => Table;
    public override IReadOnlyList<ModuleDefinition> OlderModules => VagOlder.All;
    public override IReadOnlyList<string> ExpectedModules { get; } = ["01", "03"];
    public override ModuleDefinition? FindModule(string key) => base.FindModule(key) ?? VagOlder.Find(key);
    public override IReadOnlyList<string> VinModules { get; } = ["01", "19", "17", "09"];

    /// <summary>DID names as in VW_Flash (bri3d) and ISO 14229-1.</summary>
    public override IReadOnlyList<IdentItem> IdentItems { get; } =
    [
        new(0xF187, "Spare part number", InSummary: true),
        new(0xF189, "Software version", InSummary: true),
        new(0xF191, "Hardware number"),
        new(0xF1A3, "Hardware version"),
        new(0xF197, "System name", InSummary: true),
        new(0xF18C, "ECU serial number"),
        new(0xF190, "VIN"),
        new(0xF19E, "ASAM/ODX file identifier"),
        new(0xF1A2, "ASAM/ODX file version"),
        new(0xF17C, "FAZIT identification"),
        new(0xF1AA, "Workshop system name"),
        new(0xF1AD, "Engine code letters"),
        new(0x0600, "Coding", IdentFormat.Hex),
        new(0xF186, "Active diagnostic session", IdentFormat.Hex),
    ];

    /// <summary>
    /// Older units use VW's own five-digit numbers. Only for the powertrain do those translate to P-codes; elsewhere 01056 is not P0420.
    /// </summary>
    public override string FormatDtc(ModuleDefinition m, Dtc dtc)
    {
        if (!m.IsKwp) return FormatDtc(dtc);
        var number = $"{dtc.Raw:00000}";
        return m.Category == "Powertrain" && Kwp.ToPCode(dtc) is { } p ? $"{p.Text} ({number})" : $"{number} ({dtc.Raw:X4})";
    }

    /// <summary>The maker's own codes have no free text, but their third byte still says what kind of fault it is.</summary>
    public override string DescribeDtc(Dtc dtc) =>
        base.DescribeDtc(dtc) is { Length: > 0 } text ? text : dtc.Length == 3 ? DtcDescriptions.FailureType((byte)dtc.Raw) : "";

    public override string DescribeDtc(ModuleDefinition m, Dtc dtc)
    {
        if (!m.IsKwp) return DescribeDtc(dtc);
        if (m.Category == "Powertrain" && Kwp.ToPCode(dtc) is { } p) return DescribeDtc(p);
        string text = DescribeKey($"{dtc.Raw:00000}"), symptom = Kwp.Symptom(dtc.Status);
        return text.Length == 0 || symptom.Length == 0 ? text + symptom : $"{text} - {symptom}";
    }

    protected override DtcDescriptions LoadDescriptions() => DtcDescriptions.Vag;

    public override SimulatedBus CreateSimulatedBus() => VagSimulator.CreateBus();
}
