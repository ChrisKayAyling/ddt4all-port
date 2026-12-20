using Ddt4All.App.Localization;
using Ddt4All.App.Models;
using Ddt4All.Comms;
using Ddt4All.Comms.Diagnostics;
using Ddt4All.Comms.Scanning;
using Ddt4All.Manufacturers;
using Microsoft.Extensions.Logging;

namespace Ddt4All.App.Services.Real;

/// <summary>Faults of several modules, plus the modules that could not be read.</summary>
public sealed record ModuleDtcReport(IReadOnlyList<DtcItem> Items, int ModulesRead, IReadOnlyList<string> Problems);

/// <summary>Whole-car functions of the makers with a module table (VAG, BMW, Ford). All of them throw when not connected.</summary>
public interface IModuleDiagnosticsService
{
    Task<IReadOnlyList<FoundModule>> ScanAsync(bool allModules, IProgress<ScanProgress>? progress, Action<FoundModule>? onFound, CancellationToken ct);
    Task<string?> ReadVinAsync(CancellationToken ct = default);
    /// <summary>Modules of the last complete scan of this connection; empty before one.</summary>
    IReadOnlyList<ModuleDefinition> Fitted { get; }
    /// <summary>The VIN read last over this connection.</summary>
    string? LastVin { get; }
    /// <summary>Buses the last scan could not look at, with the reason.</summary>
    IReadOnlyList<string> SkippedBuses { get; }
    /// <summary>Raised (any thread) when <see cref="Fitted"/> or <see cref="LastVin"/> changed.</summary>
    event Action? FittedChanged;
    /// <summary>Reads the open module, or with <paramref name="href"/> null every fitted module (scanning first when there was no scan yet).</summary>
    Task<ModuleDtcReport> ReadAsync(string? href, bool includeHistory, IProgress<ScanProgress>? progress = null, CancellationToken ct = default);
    /// <summary>Clears the given modules; returns the ones that refused, with the reason. Needs expert mode.</summary>
    Task<IReadOnlyList<string>> ClearAsync(IReadOnlyList<string> hrefs, CancellationToken ct = default);
    Task<IReadOnlyList<string>> ReadFreezeFrameAsync(DtcItem item, CancellationToken ct = default);
}

public sealed class ModuleDiagnosticsService : IModuleDiagnosticsService
{
    private readonly IManufacturerService _maker;
    private readonly IConnectionService _connection;
    private readonly SessionState _state;
    private readonly ILogger<ModuleDiagnosticsService>? _log;
    // modules of the last complete scan, valid for one connection and one maker
    private (IAddressableTransport Transport, ManufacturerProfile Profile, IReadOnlyList<ModuleDefinition> Modules)? _fitted;

    public ModuleDiagnosticsService(IManufacturerService maker, IConnectionService connection, SessionState state, ILogger<ModuleDiagnosticsService>? log = null)
    {
        _maker = maker; _connection = connection; _state = state; _log = log;
        connection.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IConnectionService.State)) FittedChanged?.Invoke(); };
    }

    public event Action? FittedChanged;
    private (IAddressableTransport Transport, ManufacturerProfile Profile, string Vin)? _vin;
    private bool IsCurrent(IAddressableTransport t, ManufacturerProfile p) => ReferenceEquals(t, _connection.AddressableTransport) && ReferenceEquals(p, _maker.Current);
    public IReadOnlyList<ModuleDefinition> Fitted => _fitted is { } f && IsCurrent(f.Transport, f.Profile) ? f.Modules : [];
    public string? LastVin => _vin is { } v && IsCurrent(v.Transport, v.Profile) ? v.Vin : null;
    public IReadOnlyList<string> SkippedBuses { get; private set; } = [];

    private (ManufacturerProfile Profile, IAddressableTransport Transport, ModuleDiagnostics Diag) Open()
    {
        var profile = _maker.Current;
        if (profile.UsesDefinitionDatabase) throw new InvalidOperationException(Loc.T("Not available for this manufacturer."));
        if (_connection.State != ConnectionState.Connected) throw new InvalidOperationException(Loc.T("Not connected"));
        if (_connection.AddressableTransport is not { } t) throw new InvalidOperationException(Loc.T("Not connected"));
        if (t is Ddt4All.Comms.DoIp.DoIpClient) throw new NotSupportedException(Loc.F("{0} needs an ELM327-type CAN adapter, not DoIP.", profile.Name));
        return (profile, t, new ModuleDiagnostics(profile, t, s => _log?.LogInformation("{Message}", s)));
    }

    public async Task<IReadOnlyList<FoundModule>> ScanAsync(bool allModules, IProgress<ScanProgress>? progress, Action<FoundModule>? onFound, CancellationToken ct)
    {
        var (profile, transport, diag) = Open();
        var modules = allModules ? profile.FullScanModules : profile.QuickScanModules;
        _log?.LogInformation("Scanning {Count} {Maker} modules", modules.Count, profile.Name);
        var found = await diag.ScanAsync(modules, progress, onFound, ct, older: allModules ? true : null).ConfigureAwait(false);
        foreach (var f in found) _log?.LogInformation("Found {Module} ({Address}): {Ident}", f.Module.DisplayName, ManufacturerCatalogService.CanIds(f.Module), string.Join(", ", f.Ident.Values));
        _log?.LogInformation("Scan finished: {Count} modules", found.Count);
        SkippedBuses = diag.SkippedBuses;
        _fitted = (transport, profile, found.Select(f => f.Module).ToArray());
        FittedChanged?.Invoke();
        return found;
    }

    public async Task<string?> ReadVinAsync(CancellationToken ct = default)
    {
        var (profile, transport, diag) = Open();
        var vin = await diag.ReadVinAsync(ct).ConfigureAwait(false);
        _vin = vin is null ? null : (transport, profile, vin);
        FittedChanged?.Invoke();
        return vin;
    }

    public async Task<ModuleDtcReport> ReadAsync(string? href, bool includeHistory, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        var (profile, transport, diag) = Open();
        if (href is not null)
        {
            var m = Module(profile, href);
            var dtcs = await diag.ReadDtcsAsync(m, includeHistory, ct).ConfigureAwait(false);
            return new ModuleDtcReport(dtcs.Select(d => ToItem(profile, m, d)).ToArray(), 1, []);
        }

        if (_fitted is not { } f || !ReferenceEquals(f.Transport, transport) || !ReferenceEquals(f.Profile, profile) || f.Modules.Count == 0)
        {
            var scan = await ScanAsync(false, progress, null, ct).ConfigureAwait(false);
            f = (transport, profile, scan.Select(x => x.Module).ToArray());
        }
        // Some modules are read even when the scan missed them; their silence is only reported when the car answered at all.
        var missed = profile.AlwaysReadModules.Where(k => f.Modules.All(m => m.Key != k)).Select(k => profile.FindModule(k)!).ToArray();
        var modules = f.Modules.Concat(missed).ToArray();
        var items = new List<DtcItem>();
        var problems = new List<string>();
        int read = 0;
        CanSpeed? skipped = null;       // the user did not move the switch of the adapter: ask once, not per module
        for (int i = 0; i < modules.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var m = modules[i];
            progress?.Report(new ScanProgress(i, modules.Length, m.DisplayName, items.Count));
            if (m.Bus.Speed == skipped) continue;
            try
            {
                items.AddRange((await diag.ReadDtcsAsync(m, includeHistory, ct).ConfigureAwait(false)).Select(d => ToItem(profile, m, d)));
                read++;
            }
            catch (BusUnavailableException ex) { skipped = ex.Speed; problems.Add(ex.Message); }
            catch (CommsException ex) { problems.Add($"{m.DisplayName}: {ex.Message}"); }
        }
        progress?.Report(new ScanProgress(modules.Length, modules.Length, "", items.Count));
        if (read == 0) throw new InvalidOperationException(Loc.T("No module answered. Check the ignition, the adapter and the selected manufacturer."));
        return new ModuleDtcReport(items, read, problems);
    }

    public async Task<IReadOnlyList<string>> ClearAsync(IReadOnlyList<string> hrefs, CancellationToken ct = default)
    {
        if (!_state.IsExpertMode) throw new InvalidOperationException(Loc.T("Expert mode required"));
        var (profile, _, diag) = Open();
        var problems = new List<string>();
        BusUnavailableException? skipped = null;
        foreach (var href in hrefs)
        {
            var m = Module(profile, href);
            if (skipped is not null && m.Bus.Speed == skipped.Speed) { problems.Add($"{m.DisplayName}: {skipped.Message}"); continue; }
            try
            {
                await diag.ClearDtcsAsync(m, ct).ConfigureAwait(false);
                _log?.LogInformation("Fault memory of {Module} cleared", m.DisplayName);
            }
            catch (BusUnavailableException ex) { skipped = ex; problems.Add($"{m.DisplayName}: {ex.Message}"); }
            catch (CommsException ex) { problems.Add($"{m.DisplayName}: {ex.Message}"); _log?.LogWarning("Clearing {Module} failed: {Message}", m.DisplayName, ex.Message); }
        }
        return problems;
    }

    public async Task<IReadOnlyList<string>> ReadFreezeFrameAsync(DtcItem item, CancellationToken ct = default)
    {
        if (item.ModuleHref is null || item.Raw is not { } dtc) return [];
        var (profile, _, diag) = Open();
        return (await diag.ReadFreezeFrameAsync(Module(profile, item.ModuleHref), dtc, ct).ConfigureAwait(false)).Lines;
    }

    private static ModuleDefinition Module(ManufacturerProfile profile, string href) =>
        ManufacturerRegistry.TryGetModule(href, out var p, out var m) && ReferenceEquals(p, profile) ? m
            : throw new InvalidOperationException(Loc.F("Unknown module '{0}'.", href));

    private static string KwpStatusText(byte s) =>
        Loc.T("Stored") + ", " + (Kwp.IsPresent(s) ? Loc.T("present") : Loc.T("not present")) + (Kwp.HasWarningLamp(s) ? ", " + Loc.T("warning lamp") : "");

    private static DtcItem ToItem(ManufacturerProfile p, ModuleDefinition m, Dtc d) =>
        new(p.FormatDtc(m, d), p.DescribeDtc(m, d), m.IsKwp ? KwpStatusText(d.Status) : DiagnosticsService.StatusText(d.Status), m.IsKwp ? Kwp.IsPresent(d.Status) : (d.Status & 0x01) != 0)
        { Module = m.DisplayName, ModuleHref = m.Href, Raw = d };
}

/// <summary>Sends DTC requests of module-table makers to <see cref="IModuleDiagnosticsService"/>; Renault keeps the inner service.</summary>
public sealed class ManufacturerDiagnosticsService(IDiagnosticsService inner, IManufacturerService maker, IModuleDiagnosticsService modules, IEcuSession session) : IDiagnosticsService
{
    public async Task<IReadOnlyList<DtcItem>> ReadDtcsAsync(string? ecu, CancellationToken ct = default) =>
        maker.UsesModules ? (await modules.ReadAsync(Href(), false, null, ct).ConfigureAwait(false)).Items : await inner.ReadDtcsAsync(ecu, ct).ConfigureAwait(false);

    public async Task ClearDtcsAsync(string? ecu, CancellationToken ct = default)
    {
        if (!maker.UsesModules) { await inner.ClearDtcsAsync(ecu, ct).ConfigureAwait(false); return; }
        var problems = await modules.ClearAsync([Href()], ct).ConfigureAwait(false);
        if (problems.Count > 0) throw new InvalidOperationException(problems[0]);
    }

    private string Href() => session.Href ?? throw new InvalidOperationException(Loc.T("No ECU selected"));
}

/// <summary>Scan service of the selected maker.</summary>
public sealed class ManufacturerScanService(IScanService inner, IManufacturerService maker, IModuleDiagnosticsService modules, IConnectionService connection) : IScanService
{
    /// <summary><see cref="ScanRequest.Project"/> value for "every known module" (null: the common ones).</summary>
    public const string AllModules = "*";

    public bool CanScan => maker.UsesModules ? connection.State == ConnectionState.Connected && connection.AddressableTransport is not null : inner.CanScan;

    public async Task<IReadOnlyList<FoundEcu>> ScanAsync(ScanRequest request, IProgress<ScanProgress>? progress, Action<FoundEcu>? onFound, CancellationToken ct)
    {
        if (!maker.UsesModules) return await inner.ScanAsync(request, progress, onFound, ct).ConfigureAwait(false);
        var profile = maker.Current;
        var found = await modules.ScanAsync(request.Project == AllModules, progress, f => onFound?.Invoke(ToFound(profile, f)), ct).ConfigureAwait(false);
        return found.Select(f => ToFound(profile, f)).ToArray();
    }

    private static FoundEcu ToFound(ManufacturerProfile profile, FoundModule f)
    {
        var ident = string.Join(" · ", profile.IdentItems.Where(i => i.InSummary && f.Ident.ContainsKey(i.Did)).Select(i => f.Ident[i.Did]));
        var ids = ManufacturerCatalogService.CanIds(f.Module);
        return new FoundEcu(f.Module.Address, f.Module.Category, f.Module.Bus.Protocol == EcuProtocol.VwTp20 ? "TP2.0" : f.Module.IsKwp ? "KWP2000" : profile.HasMsCan && f.Module.Bus.Speed == CanSpeed.Kbps125 ? "MS-CAN" : profile.HasMsCan ? "HS-CAN" : "CAN", "", "", "", "", FoundEcuMatch.Exact, f.Module.Href, f.Module.Name, null, f.Module.Bus)
        { IdentText = ident.Length > 0 ? $"{ident} · {ids}" : ids };
    }
}
