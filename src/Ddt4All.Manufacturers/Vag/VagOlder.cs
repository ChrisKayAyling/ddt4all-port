using System.Globalization;
using Ddt4All.Comms;

namespace Ddt4All.Manufacturers.Vag;

/// <summary>
/// Control units from before UDS (roughly 2004-2012, e.g. Passat B6/B7): KWP2000, carried by TP2.0 or, for some powertrain units, by ISO-TP.
/// TP2.0 uses logical addresses that only partly match the VCDS numbers, so a scan tries all of them and shows what each unit calls itself.
/// </summary>
internal static class VagOlder
{
    public const string TpPrefix = "tp", KwpPrefix = "kwp";

    /// <summary>Logical addresses known from PyVCDS, with the UDS table entry that is the same unit.</summary>
    private static readonly Dictionary<byte, (string Name, string Category, string Same)> Known = new()
    {
        [0x01] = ("Engine electronics", "Powertrain", "01"), [0x02] = ("Transmission electronics", "Powertrain", "02"),
        [0x03] = ("ABS brakes", "Chassis", "03"), [0x05] = ("Airbag", "Body", "15"), [0x09] = ("Power steering", "Chassis", "44"),
        [0x19] = ("Parking brake", "Chassis", "53"), [0x1F] = ("Gateway", "Body", "19"),
    };

    /// <summary>
    /// Block 001 of VW group ABS units usually holds the wheel speeds, in this order. Each field still reports its own unit, so other contents
    /// are not taken for a speed.
    /// </summary>
    private static readonly Dictionary<int, (string[] Names, string Unit)> AbsBlocks = new()
    {
        [1] = (["Wheel speed front left", "Wheel speed front right", "Wheel speed rear left", "Wheel speed rear right"], "km/h"),
    };
    private static readonly Dictionary<int, (string[] Names, string Unit)> NoBlocks = new();

    public static IReadOnlyList<ModuleDefinition> All { get; } =
        [Kwp("01", "Engine electronics", 0x7E0), Kwp("02", "Transmission electronics", 0x7E1), .. Enumerable.Range(1, 0x7F).Select(a => Tp((byte)a))];

    public static ModuleDefinition? Find(string key) => All.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));

    private static ModuleDefinition Kwp(string key, string name, uint tx) => new(ManufacturerId.Vag, KwpPrefix + key, key, name, "Powertrain",
        new EcuAddress { Name = $"{key} {name}", TxId = tx, RxId = tx + 8, PadByte = 0x55, ResponseTimeoutMs = 800 }, true) { IsKwp = true, SameAs = key };

    private static ModuleDefinition Tp(byte a)
    {
        var text = a.ToString("X2", CultureInfo.InvariantCulture);
        bool known = Known.TryGetValue(a, out var k);
        var name = known ? k.Name : "Control unit " + text;
        return new ModuleDefinition(ManufacturerId.Vag, TpPrefix + text, "TP " + text, name, known ? k.Category : "Other", new EcuAddress
        {
            Name = $"TP {text} {name}", Protocol = EcuProtocol.VwTp20, FuncAddress = a, TxId = VwTp.SetupId, RxId = VwTp.SetupId + a,
            StartSession = new byte[] { 0x10, 0x89 }, ResponseTimeoutMs = 100,
        }, known) { IsKwp = true, SameAs = known ? k.Same : null, HasGenericName = !known, MeasuringBlocks = a == 0x03 ? AbsBlocks : NoBlocks };
    }
}
