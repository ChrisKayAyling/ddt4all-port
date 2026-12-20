using Ddt4All.Comms.Simulation;
using Ddt4All.Manufacturers.Ford.Live;

namespace Ddt4All.Manufacturers.Ford;

/// <summary>
/// Ford, ported from the FordDiag tool: UDS on HS-CAN (OBD pins 6/14, 500 kbit/s) and MS-CAN (pins 3/11, 125 kbit/s), engine values over
/// standard OBD, model specific values from the OBDb project. Coding, service procedures and captures live in the sub namespaces.
/// </summary>
public sealed class FordProfile : ManufacturerProfile
{
    public override ManufacturerId Id => ManufacturerId.Ford;
    public override string SettingsId => "ford";
    public override string Name => "Ford";

    private static readonly ModuleDefinition[] Named = [.. FordModules.Known, .. FordModules.CoreOnOtherBus];
    /// <summary>The named units, and the others the chosen model has values for.</summary>
    public override IReadOnlyList<ModuleDefinition> Modules => SignalSet is not { } set ? Named
        : Named.Concat(set.Modules.Where(h => h is >= 0x600 and < 0x7F8 && Named.All(m => m.Bus.TxId != h)).Select(h => FordModules.Get(h, false))).ToArray();

    /// <summary>The common units on both buses, plus those the chosen model has values for. HS-CAN comes first, so a manual switch is moved once.</summary>
    public override IReadOnlyList<ModuleDefinition> QuickScanModules
    {
        get
        {
            var ids = FordModules.Known.Where(m => m.IsCore).Select(m => m.Bus.TxId)
                .Concat(SignalSet?.Modules.Where(h => h is >= 0x600 and < 0x7F8) ?? []).Distinct().ToArray();
            return OnBothBuses(ids);
        }
    }

    /// <summary>Request ids 700-7DF like FORScan's full scan, and the powertrain units 7E0-7E7.</summary>
    public override IReadOnlyList<ModuleDefinition> FullScanModules { get; } = OnBothBuses(Enumerable.Range(0x700, 0xE8).Select(i => (uint)i).ToArray());

    private static ModuleDefinition[] OnBothBuses(uint[] ids) => ids.Select(i => FordModules.Get(i, false)).Concat(ids.Select(i => FordModules.Get(i, true))).ToArray();

    public override ModuleDefinition? FindModule(string key) => FordModules.Find(key);
    /// <summary>Body control knows the VIN too; newer cars have it on HS-CAN.</summary>
    public override IReadOnlyList<string> VinModules { get; } = ["7E0", "726-HS", "726"];

    public override IReadOnlyList<IdentItem> IdentItems { get; } =
    [
        new(0xF190, "VIN"),
        new(0xF188, "Software / strategy part number", InSummary: true),
        new(0xF113, "Assembly part number", InSummary: true),
        new(0xF124, "Calibration part number"),
        new(0xF187, "Spare part number"),
        new(0xF18C, "ECU serial number"),
    ];

    /// <summary>Reading the VIN, as FordDiag does: some units ignore tester present outside a session.</summary>
    public override IReadOnlyList<byte> ProbeRequest { get; } = [0x22, 0xF1, 0x90];
    public override int ScanTimeoutMs => 250;
    public override bool UsesObdRequests => true;
    public override bool HasMsCan => true;

    protected override DtcDescriptions LoadDescriptions() => DtcDescriptions.Sae;

    // ---- vehicle model

    /// <summary>Values of the model the user chose, null for none.</summary>
    public PidSet? SignalSet { get; set; }
    /// <summary>Model year, when known: some values exist only in certain years.</summary>
    public int? ModelYear { get; set; }
    /// <summary>Also offer values the source project marks as unverified.</summary>
    public bool IncludeExperimental { get; set; }

    public override IReadOnlyList<ModelSignal> SignalsFor(ModuleDefinition m) =>
        SignalSet is not { } set ? [] : set.Commands.Where(c => c.Header == m.Bus.TxId && c.AppliesTo(ModelYear) && (IncludeExperimental || !c.Experimental)).SelectMany(c => c.Signals.Select(s => s.ToModelSignal(c.Did))).ToArray();

    public override SimulatedBus CreateSimulatedBus() => FordSimulator.Create().Hs;
}
