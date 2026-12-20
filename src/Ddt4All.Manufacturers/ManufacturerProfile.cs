using Ddt4All.Comms;
using Ddt4All.Comms.Diagnostics;
using Ddt4All.Comms.Simulation;
using Ddt4All.Core.Codec;

namespace Ddt4All.Manufacturers;

public enum ManufacturerId { Renault, Vag, Bmw, Ford }

/// <summary>One control unit a manufacturer's cars may have, and how to reach it.</summary>
/// <param name="Manufacturer">The car maker.</param>
/// <param name="Key">Unique within the manufacturer, e.g. "01" (also the second half of <see cref="Href"/>).</param>
/// <param name="Address">Address as the trade knows it (VCDS/ODIS number, BMW diagnostic address), for display.</param>
/// <param name="Name">Plain-language name.</param>
/// <param name="Category">Area of the car, used for grouping.</param>
/// <param name="Bus">CAN identifiers and timing.</param>
/// <param name="IsCore">Commonly fitted: part of the quick scan, and retried with a longer timeout when silent.</param>
public sealed record ModuleDefinition(ManufacturerId Manufacturer, string Key, string Address, string Name, string Category, EcuAddress Bus, bool IsCore)
{
    /// <summary>Catalog key, e.g. "vag:01". Never collides with ecu.zip file names.</summary>
    public string Href => ManufacturerRegistry.Prefix(Manufacturer) + Key;
    public string DisplayName => $"{Address} {Name}";
    public IReadOnlyList<LiveValue> LiveValues { get; init; } = [];
    /// <summary>Speaks KWP2000 instead of UDS.</summary>
    public bool IsKwp { get; init; }
    /// <summary>Known contents of measuring blocks (KWP2000): block number to the names of its fields and the unit they share.</summary>
    public IReadOnlyDictionary<int, (string[] Names, string Unit)> MeasuringBlocks { get; init; } = new Dictionary<int, (string[], string)>();
    /// <summary>Key of the UDS table entry for the same unit; a scan does not look for it again when that one answered.</summary>
    public string? SameAs { get; init; }
    /// <summary>Nothing is known about this address: a scan uses the name the unit reports.</summary>
    public bool HasGenericName { get; init; }
}

public enum IdentFormat { Ascii, Hex }

/// <summary>An identification record read with service 22.</summary>
public sealed record IdentItem(ushort Did, string Name, IdentFormat Format = IdentFormat.Ascii, bool InSummary = false, int MaxLength = 64);

/// <summary>A numeric value read with service 22: <c>raw * Step / DivideBy + Offset</c>, raw being big-endian and, unless <c>Signed</c>, unsigned. <c>At</c> is its first byte in the record. With <c>Service</c> 01 it is a standard OBD value and <c>Did</c> its PID.</summary>
public sealed record LiveValue(ushort Did, string Name, string Unit, int Bytes, double Step = 1, double Offset = 0, double DivideBy = 1, string Format = "0", int At = 0, bool Signed = false, byte Service = 0x22)
{
    public double Scale(uint raw) => raw * Step / DivideBy + Offset;
}

/// <summary>A value of the vehicle model the user chose, read with service 22. <c>Signal</c> counts its bits from the first byte after the DID.</summary>
public sealed record ModelSignal(ushort Did, string Name, string Group, string Unit, BitSignal Signal, IReadOnlyDictionary<long, string> Texts);

/// <summary>
/// Everything that differs between car makers. Renault keeps using the ecu.zip definition database
/// (<see cref="UsesDefinitionDatabase"/>); the others bring a module table and talk plain UDS.
/// </summary>
public abstract class ManufacturerProfile
{
    private DtcDescriptions? _descriptions;
    private string? _userDescriptionsPath;

    public abstract ManufacturerId Id { get; }
    /// <summary>Stable id for the settings file.</summary>
    public abstract string SettingsId { get; }
    public abstract string Name { get; }
    /// <summary>True when ECUs come from ecu.zip rather than from <see cref="Modules"/>.</summary>
    public virtual bool UsesDefinitionDatabase => false;

    public virtual IReadOnlyList<ModuleDefinition> Modules => [];
    /// <summary>The modules of a quick scan (default: the commonly fitted ones).</summary>
    public virtual IReadOnlyList<ModuleDefinition> QuickScanModules => Modules.Where(m => m.IsCore).ToArray();
    /// <summary>Every module worth probing in a full scan (default: all known ones).</summary>
    public virtual IReadOnlyList<ModuleDefinition> FullScanModules => Modules;
    /// <summary>Addresses of units from before UDS, tried after the normal scan.</summary>
    public virtual IReadOnlyList<ModuleDefinition> OlderModules => [];
    /// <summary>A quick scan also tries <see cref="OlderModules"/> when one of these is missing. A full scan always does.</summary>
    public virtual IReadOnlyList<string> ExpectedModules => [];
    public virtual IReadOnlyList<IdentItem> IdentItems => [];
    /// <summary>Keys of the modules asked for the VIN, best first.</summary>
    public virtual IReadOnlyList<string> VinModules => [];
    /// <summary>Keys of modules that are read for faults even when the scan did not find them.</summary>
    public virtual IReadOnlyList<string> AlwaysReadModules => [];

    /// <summary>Status mask of "19 02" for a normal fault read.</summary>
    public virtual byte DtcMask => 0xAF;
    /// <summary>Status mask that also returns inactive history (equal to <see cref="DtcMask"/> when there is no such option).</summary>
    public virtual byte HistoryDtcMask => DtcMask;
    public bool HasHistoryOption => HistoryDtcMask != DtcMask;

    /// <summary>Any answer to this request, also a refusal, proves that a module is there.</summary>
    public virtual IReadOnlyList<byte> ProbeRequest { get; } = [0x3E, 0x00];
    /// <summary>Live values are read with service 01 (standard OBD), so that has to work without expert mode. It can only read.</summary>
    public virtual bool UsesObdRequests => false;
    /// <summary>Some modules sit on a second CAN bus that not every adapter reaches, see <see cref="MsCanAccess"/>.</summary>
    public virtual bool HasMsCan => false;
    /// <summary>Extra values of a module that depend on the vehicle model.</summary>
    public virtual IReadOnlyList<ModelSignal> SignalsFor(ModuleDefinition m) => [];

    /// <summary>Adapter timeout for the first scan pass, and for the second look at core modules.</summary>
    public virtual int ScanTimeoutMs => 200;
    public virtual int RetryTimeoutMs => 800;

    public virtual ModuleDefinition? FindModule(string key) => Modules.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>The fault code the way this maker's tools print it.</summary>
    public virtual string FormatDtc(Dtc dtc) => dtc.Text;
    /// <summary>As <see cref="FormatDtc(Dtc)"/>, for makers whose code numbering depends on the unit.</summary>
    public virtual string FormatDtc(ModuleDefinition m, Dtc dtc) => FormatDtc(dtc);
    public virtual string DescribeDtc(ModuleDefinition m, Dtc dtc) => DescribeDtc(dtc);
    /// <summary>File the user can add own descriptions to (6 hex digits, P-code or the five-digit number of an older VW unit -> text); set by the app.</summary>
    public string? UserDescriptionsPath { get => _userDescriptionsPath; set { _userDescriptionsPath = value; _descriptions = null; } }
    protected virtual DtcDescriptions LoadDescriptions() => DtcDescriptions.Empty;
    private DtcDescriptions Descriptions => _descriptions ??= LoadDescriptions().With(DtcDescriptions.FromFile(UserDescriptionsPath));
    /// <summary>Plain-language text, or "" when the code is not known.</summary>
    public virtual string DescribeDtc(Dtc dtc) => Descriptions.Describe(dtc);
    /// <summary>Text stored under exactly this key, or "".</summary>
    protected string DescribeKey(string key) => Descriptions.Find(key);

    /// <summary>A simulated car of this maker (null: the app's own ecu.zip based simulator).</summary>
    public virtual SimulatedBus? CreateSimulatedBus() => null;
}

/// <summary>Renault / Dacia / Nissan: the original DDT4All behaviour, driven by ecu.zip.</summary>
public sealed class RenaultProfile : ManufacturerProfile
{
    public override ManufacturerId Id => ManufacturerId.Renault;
    public override string SettingsId => "renault";
    public override string Name => "Renault / Dacia / Nissan";
    public override bool UsesDefinitionDatabase => true;
}

public static class ManufacturerRegistry
{
    public static IReadOnlyList<ManufacturerProfile> All { get; } = [new RenaultProfile(), new Vag.VagProfile(), new Bmw.BmwProfile(), new Ford.FordProfile()];
    public static ManufacturerProfile Default => All[0];

    public static ManufacturerProfile Get(ManufacturerId id) => All.First(p => p.Id == id);
    /// <summary>Profile for a settings value; unknown or missing values give Renault.</summary>
    public static ManufacturerProfile FromSettings(string? id) => All.FirstOrDefault(p => string.Equals(p.SettingsId, id, StringComparison.OrdinalIgnoreCase)) ?? Default;

    internal static string Prefix(ManufacturerId id) => id.ToString().ToLowerInvariant() + ":";

    /// <summary>Resolves "vag:01" / "bmw:12" / "ford:7E0"; false for ecu.zip names.</summary>
    public static bool TryGetModule(string? href, out ManufacturerProfile profile, out ModuleDefinition module)
    {
        profile = Default; module = null!;
        if (href is null) return false;
        foreach (var p in All)
        {
            var prefix = Prefix(p.Id);
            if (p.UsesDefinitionDatabase || !href.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (p.FindModule(href[prefix.Length..]) is not { } m) return false;
            profile = p; module = m;
            return true;
        }
        return false;
    }
}
