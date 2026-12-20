using System.Globalization;
using Ddt4All.Comms;

namespace Ddt4All.Manufacturers.Ford;

/// <summary>
/// The control units of Ford cars. A unit is known by its 11-bit request id (726 = body control); it answers on id + 8. Which of the two
/// CAN networks of the OBD socket it sits on depends on model and year, so every unit exists once per bus: the key is "726" on the bus it
/// usually has and "726-HS" / "726-MS" on the other one.
/// </summary>
/// <remarks>
/// PCM and TCM follow ISO 15765-4. ABS, BCM, IPC, AWD and GFM are documented in Ford as-built data and open-source projects, APIM is as reported by
/// the community. The other names come from the headings of the CyanLabs as-built database and are not part of a quick scan.
/// </remarks>
public static class FordModules
{
    private const string Hs = "HS-CAN", Ms = "MS-CAN";

    private sealed record Unit(uint Id, string Abbrev, string Name, string Category, bool OnMs = false, bool Core = false);

    private static readonly Unit[] Units =
    [
        new(0x7E0, "PCM", "Engine / powertrain", "Powertrain", Core: true),
        new(0x7E1, "TCM", "Transmission", "Powertrain", Core: true),
        new(0x760, "ABS", "Brakes and stability", "Chassis", Core: true),
        new(0x703, "AWD", "All-wheel drive", "Chassis", Core: true),
        new(0x7D2, "GFM", "Gateway / front module", "Body", Core: true),
        new(0x726, "BCM", "Body control", "Body", OnMs: true, Core: true),
        new(0x720, "IPC", "Instrument cluster", "Body", OnMs: true, Core: true),
        new(0x7D0, "APIM", "SYNC", "Infotainment", OnMs: true, Core: true),
        new(0x706, "IPMA", "Front camera", "Driver assistance"),
        new(0x714, "HSWM", "Heated steering wheel", "Comfort"),
        new(0x724, "SCCM", "Steering column", "Body"),
        new(0x727, "ACM", "Audio", "Infotainment"),
        new(0x730, "PSCM", "Power steering", "Chassis"),
        new(0x733, "HVAC", "Climate", "Comfort"),
        new(0x736, "PAM", "Parking aid", "Driver assistance"),
        new(0x737, "RCM", "Airbag", "Body"),
        new(0x754, "TCU", "Telematics", "Infotainment"),
        new(0x783, "DSP", "Amplifier", "Infotainment"),
        new(0x7A7, "FCIM", "Front controls", "Infotainment"),
        new(0x7B1, "IPMB", "Camera processing", "Driver assistance"),
        new(0x7C5, "SECM", "Steering effort", "Chassis"),
        new(0x7D5, "DACMC", "Digital audio", "Infotainment"),
    ];

    private static readonly Dictionary<(uint Id, bool Ms), ModuleDefinition> Cache = new();

    /// <summary>The named units on their usual bus.</summary>
    public static IReadOnlyList<ModuleDefinition> Known { get; } = Units.Select(u => Get(u.Id, u.OnMs)).ToArray();
    /// <summary>The commonly fitted units as they look when a car has them on the other bus.</summary>
    public static IReadOnlyList<ModuleDefinition> CoreOnOtherBus { get; } = Units.Where(u => u.Core).Select(u => Get(u.Id, !u.OnMs)).ToArray();

    public static ModuleDefinition Get(uint id, bool onMsCan)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue((id, onMsCan), out var m)) return m;
            return Cache[(id, onMsCan)] = Create(id, onMsCan);
        }
    }

    private static ModuleDefinition Create(uint id, bool ms)
    {
        var unit = Units.FirstOrDefault(u => u.Id == id);
        bool usual = (unit?.OnMs ?? false) == ms;
        string address = id.ToString("X3", CultureInfo.InvariantCulture), bus = ms ? Ms : Hs;
        string name = unit is null ? "Module " + address : $"{unit.Abbrev} - {unit.Name}";
        return new ModuleDefinition(ManufacturerId.Ford, usual ? address : $"{address}-{(ms ? "MS" : "HS")}", address, usual ? name : $"{name} ({bus})", unit?.Category ?? "Other",
            new EcuAddress { Name = unit?.Abbrev ?? address, TxId = id, RxId = id + 8, Speed = ms ? CanSpeed.Kbps125 : CanSpeed.Kbps500 }, usual && unit is { Core: true })
        {
            SameAs = usual ? null : address,
            LiveValues = id == 0x7E0 ? FordObd.Values : [],
        };
    }

    /// <summary>"726", "726-HS", "726-MS"; ids outside 600-7F7 are no request ids.</summary>
    public static ModuleDefinition? Find(string key)
    {
        var parts = key.Split('-');
        if (parts.Length > 2 || !TryParseId(parts[0], out var id)) return null;
        bool usualMs = Units.FirstOrDefault(u => u.Id == id)?.OnMs ?? false;
        if (parts.Length == 1) return Get(id, usualMs);
        bool? ms = parts[1].ToUpperInvariant() switch { "MS" => true, "HS" => false, _ => null };
        return ms is { } b ? Get(id, b) : null;
    }

    private static bool TryParseId(string text, out uint id) =>
        uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out id) && text.Length == 3 && id is >= 0x600 and < 0x7F8;

    /// <summary>A module address as written in as-built data and definition files: "726", "0x7E0".</summary>
    public static bool TryParseAddress(string text, out uint id)
    {
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
        id = 0;
        return text.Length == 3 && uint.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out id) && id is >= 0x700 and <= 0x7FF;
    }

    /// <summary>"BCM" for 726; the address itself when the unit has no name.</summary>
    public static string Abbrev(uint id) => Units.FirstOrDefault(u => u.Id == id)?.Abbrev ?? id.ToString("X3", CultureInfo.InvariantCulture);
    public static bool IsMsCan(this ModuleDefinition m) => m.Bus.Speed == CanSpeed.Kbps125;
}

/// <summary>Standard OBD values (service 01, SAE J1979) that FordDiag offers for the engine.</summary>
internal static class FordObd
{
    private static readonly byte[] Pids = [0x0C, 0x0D, 0x05, 0x04, 0x11, 0x0B, 0x0F, 0x10, 0x0E, 0x06, 0x07, 0x2F, 0x42, 0x46, 0x5C];

    /// <summary>The scaling is the one of <see cref="ObdValues"/>, which lists the same values by the data identifier F400 + PID.</summary>
    public static IReadOnlyList<LiveValue> Values { get; } =
        Pids.Select(p => ObdValues.All.First(v => v.Did == (0xF400 | p)) with { Did = p, Service = 0x01 }).ToArray();
}
