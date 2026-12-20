using System.Globalization;
using System.Text;
using Ddt4All.Comms;
using Ddt4All.Comms.Diagnostics;
using Ddt4All.Comms.Scanning;

namespace Ddt4All.Manufacturers;

/// <summary>A module that answered a scan, with the identification strings it gave (by DID).</summary>
public sealed record FoundModule(ModuleDefinition Module, IReadOnlyDictionary<ushort, string> Ident);

/// <summary>Stored context of one fault: lines ready for display.</summary>
public sealed record FreezeFrame(IReadOnlyList<string> Lines)
{
    public bool IsEmpty => Lines.Count == 0;
}

/// <summary>UDS diagnostics over a manufacturer's module table: scan, identification, fault memory, freeze frames, VIN.</summary>
public sealed class ModuleDiagnostics
{
    /// <summary>Adapter errors in a row, with nothing found yet, after which a scan gives up (ignition off, wrong bus...).</summary>
    private const int MaxLeadingErrors = 4;
    private readonly ManufacturerProfile _profile;
    private readonly ModuleBus _bus;
    private readonly Action<string>? _log;
    private readonly List<string> _skippedBuses = [];

    public ModuleDiagnostics(ManufacturerProfile profile, IAddressableTransport transport, Action<string>? log = null)
    {
        _profile = profile; _bus = ModuleBus.For(transport); _log = log;
    }

    // ------------------------------------------------------------------ scan

    /// <summary>Buses the last scan could not look at, with the reason; empty when everything was scanned.</summary>
    public IReadOnlyList<string> SkippedBuses => _skippedBuses;

    /// <summary>
    /// Sends every module the maker's <see cref="ManufacturerProfile.ProbeRequest"/>; any answer, also a refusal, means it is fitted. Core modules that stayed silent get a
    /// second, slower try (the airbag behind a gateway can need it).
    /// Buses are scanned one after the other; one that is out of reach is skipped and named in <see cref="SkippedBuses"/>.
    /// </summary>
    /// <param name="older">Also look for units from before UDS. Null: when one of the maker's <see cref="ManufacturerProfile.ExpectedModules"/> stayed silent.</param>
    public async Task<IReadOnlyList<FoundModule>> ScanAsync(IReadOnlyList<ModuleDefinition> modules, IProgress<ScanProgress>? progress = null,
        Action<FoundModule>? onFound = null, CancellationToken ct = default, bool? older = false)
    {
        var found = new List<FoundModule>();
        var silent = new List<ModuleDefinition>();
        int done = 0, total = modules.Count, leadingErrors = 0;
        bool anyOnBus = false;
        _skippedBuses.Clear();
        progress?.Report(new ScanProgress(0, total, "", 0));

        async Task ProbeAsync(ModuleDefinition m, int timeoutMs, bool collectSilent)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(new ScanProgress(done, total, m.DisplayName, found.Count));
            bool present = false;
            try { present = await IsPresentAsync(m, timeoutMs, ct).ConfigureAwait(false); leadingErrors = 0; }
            catch (ElmErrorException ex)
            {
                _log?.Invoke($"{m.DisplayName}: {ex.Message}");
                if (!anyOnBus && ++leadingErrors >= MaxLeadingErrors) throw;
            }
            if (present)
            {
                var ident = await ReadIdentAsync(m, summaryOnly: true, ct).ConfigureAwait(false);
                if (m.HasGenericName && ident.TryGetValue(0xF197, out var own)) m = m with { Name = own };
                var f = new FoundModule(m, ident);
                anyOnBus = true;
                found.Add(f);
                onFound?.Invoke(f);
            }
            else if (collectSilent && m.IsCore) silent.Add(m);
            done++;
            progress?.Report(new ScanProgress(done, total, m.DisplayName, found.Count));
        }

        bool Has(string? key) => key is not null && found.Any(f => f.Module.Key == key || f.Module.SameAs == key);

        var buses = modules.GroupBy(m => m.Bus.Speed).Select(g => g.ToArray()).ToArray();
        CommsException? busError = null;
        foreach (var bus in buses)
        {
            int expected = done + bus.Length, others = total - expected;
            silent.Clear();
            leadingErrors = 0; anyOnBus = false;
            try
            {
                // the same unit can be listed on two buses: the second one is left out when the first answered
                foreach (var m in bus)
                    if (Has(m.SameAs ?? m.Key)) done++;
                    else await ProbeAsync(m, _profile.ScanTimeoutMs, true).ConfigureAwait(false);
                var retry = silent.ToArray();
                total += retry.Length; expected += retry.Length;
                foreach (var m in retry) await ProbeAsync(m, _profile.RetryTimeoutMs, false).ConfigureAwait(false);
            }
            catch (CommsException ex) when (buses.Length > 1 && ex is ElmErrorException or BusUnavailableException)
            {
                var name = bus[0].Bus.Speed == CanSpeed.Kbps125 ? "MS-CAN" : "HS-CAN";
                _log?.Invoke($"{name} skipped: {ex.Message}");
                _skippedBuses.Add($"{name}: {ex.Message}");
                busError ??= ex;
                done = expected; total = expected + others;
            }
        }
        if (found.Count == 0 && busError is ElmErrorException) throw busError;

        if (older ?? _profile.ExpectedModules.Any(k => !Has(k)))
        {
            total += _profile.OlderModules.Count;
            foreach (var m in _profile.OlderModules)
            {
                if (Has(m.SameAs)) { done++; continue; }
                await ProbeAsync(m, _profile.RetryTimeoutMs, false).ConfigureAwait(false);
            }
            if (_profile.OlderModules.Count > 0 && !Has("01") && _profile.FindModule("01") is { } engine) await LogObdAsync(engine, ct).ConfigureAwait(false);
        }

        var order = modules.Select((m, i) => (m.Key, i)).ToDictionary(x => x.Key, x => x.i);
        return found.OrderBy(f => order.GetValueOrDefault(f.Module.Key, int.MaxValue)).ToList();
    }

    /// <summary>For the log only: does an engine that answers no diagnostic protocol we know at least speak standard OBD?</summary>
    private async Task LogObdAsync(ModuleDefinition engine, CancellationToken ct)
    {
        string answer;
        try { answer = Hex.ToString(await SendAsync(engine, [0x01, 0x00], ct, _profile.RetryTimeoutMs).ConfigureAwait(false), spaced: true); }
        catch (CommsException ex) { answer = ex.Message; }
        _log?.Invoke($"No engine unit found. Standard OBD request 01 00 on {engine.Bus.TxHex}: {answer}");
    }

    private async Task<bool> IsPresentAsync(ModuleDefinition m, int timeoutMs, CancellationToken ct)
    {
        if (m.Bus.Protocol == EcuProtocol.VwTp20)
        {
            // Opening the channel is the question. A refusal or a broken-off handshake still means somebody is there.
            try { return await _bus.RunAsync(m.Bus, _ => Task.FromResult(true), ct).ConfigureAwait(false); }
            catch (EcuTimeoutException) { return false; }
            catch (ProtocolException ex) { _log?.Invoke($"{m.DisplayName}: {ex.Message}"); return true; }
        }
        try
        {
            var r = await SendAsync(m, m.IsKwp ? [0x1A, 0x9B] : [.. _profile.ProbeRequest], ct, timeoutMs).ConfigureAwait(false);
            return r.Length > 0;
        }
        catch (EcuTimeoutException) { return false; }
        catch (ProtocolException) { return false; }
    }

    // ------------------------------------------------------------------ identification

    public async Task<IReadOnlyDictionary<ushort, string>> ReadIdentAsync(ModuleDefinition m, bool summaryOnly = false, CancellationToken ct = default)
    {
        if (m.IsKwp) return await ReadKwpIdentAsync(m, ct).ConfigureAwait(false);
        var result = new Dictionary<ushort, string>();
        foreach (var item in _profile.IdentItems)
        {
            if (summaryOnly && !item.InSummary) continue;
            try
            {
                var data = await _bus.RunAsync(m.Bus, async t => await t.ReadDataByIdentifierAsync(item.Did, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
                var text = item.Format == IdentFormat.Ascii ? CleanAscii(data) : Hex.ToString(data, spaced: true);
                if (text.Length > 0) result[item.Did] = text;
            }
            catch (CommsException ex) { _log?.Invoke($"{m.DisplayName}: {item.Name}: {ex.Message}"); }
        }
        return result;
    }

    private async Task<IReadOnlyDictionary<ushort, string>> ReadKwpIdentAsync(ModuleDefinition m, CancellationToken ct)
    {
        foreach (byte id in new byte[] { 0x9B, 0x91 })
            try
            {
                var r = await _bus.RunAsync(m.Bus, async t => await t.RequestPositiveAsync(new byte[] { 0x1A, id }, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
                if (Kwp.ParseIdent(r) is { Count: > 0 } ident) return ident;
            }
            catch (CommsException ex) { _log?.Invoke($"{m.DisplayName}: identification {id:X2}: {ex.Message}"); }
        return new Dictionary<ushort, string>();
    }

    /// <summary>VIN from the first module that knows it, or null.</summary>
    public async Task<string?> ReadVinAsync(CancellationToken ct = default)
    {
        foreach (var key in _profile.VinModules)
        {
            if (_profile.FindModule(key) is not { } m) continue;
            try
            {
                var data = await _bus.RunAsync(Patient(m), async t => await t.ReadDataByIdentifierAsync(0xF190, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
                if (CleanAscii(data) is { Length: > 0 } vin) return vin;
            }
            catch (CommsException) { /* next module */ }
        }
        return null;
    }

    internal static string CleanAscii(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder(data.Length);
        foreach (var b in data) if (b is >= 0x20 and < 0x7F) sb.Append((char)b);
        return sb.ToString().Trim();
    }

    // ------------------------------------------------------------------ fault memory

    public async Task<IReadOnlyList<Dtc>> ReadDtcsAsync(ModuleDefinition m, bool includeHistory = false, CancellationToken ct = default) =>
        m.IsKwp ? await ReadKwpDtcsAsync(m, ct).ConfigureAwait(false) : await _bus.RunAsync(Patient(m), async t => await t.ReadDtcsUdsAsync(includeHistory ? _profile.HistoryDtcMask : _profile.DtcMask, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    /// <summary>Tries the usual request forms; a unit that refuses them all is asked once more in the diagnostic session.</summary>
    private Task<IReadOnlyList<Dtc>> ReadKwpDtcsAsync(ModuleDefinition m, CancellationToken ct) => _bus.RunAsync(Patient(m), async t =>
    {
        bool session = m.Bus.Protocol == EcuProtocol.VwTp20;        // started with the channel
        while (true)
        {
            NegativeResponseException? refused = null;
            foreach (byte kind in new byte[] { 0x02, 0x00 })
                try
                {
                    var dtcs = Kwp.ParseDtcs(await t.RequestPositiveAsync(new byte[] { 0x18, kind, 0xFF, 0x00 }, ct).ConfigureAwait(false));
                    // 02 asks for VW's own numbers; 00 gives powertrain codes as P-codes.
                    return kind == 0x00 && m.Category == "Powertrain" ? dtcs.Select(Kwp.FromPCode).ToArray() : dtcs;
                }
                catch (NegativeResponseException ex) { refused = ex; }
            if (session) throw refused!;
            session = true;
            await t.RequestAsync(new byte[] { 0x10, 0x89 }, ct).ConfigureAwait(false);
        }
    }, ct);

    /// <summary>Clears all groups (14 FF 00); a unit that refuses is asked once more in the diagnostic session.</summary>
    private Task ClearKwpDtcsAsync(ModuleDefinition m, CancellationToken ct) => _bus.RunAsync(Patient(m), async t =>
    {
        try { await t.ClearDtcsKwpAsync(ct: ct).ConfigureAwait(false); return true; }
        catch (NegativeResponseException ex) { _log?.Invoke($"{m.DisplayName}: {ex.Message}; retrying in the diagnostic session"); }
        await t.RequestAsync(new byte[] { 0x10, 0x89 }, ct).ConfigureAwait(false);
        await t.ClearDtcsKwpAsync(ct: ct).ConfigureAwait(false);
        return true;
    }, ct);

    /// <summary>
    /// Clears the fault memory (14 FF FF FF). A module that refuses in the default session is asked again in the extended session
    /// and put back into the default one afterwards. Callers must have checked expert mode and asked the user.
    /// </summary>
    public Task ClearDtcsAsync(ModuleDefinition m, CancellationToken ct = default) => m.IsKwp ? ClearKwpDtcsAsync(m, ct) : _bus.RunAsync(Patient(m), async t =>
    {
        try { await t.ClearDtcsUdsAsync(ct: ct).ConfigureAwait(false); return true; }
        catch (NegativeResponseException ex) when (ex.Code is 0x22 or 0x33 or 0x7E or 0x7F)
        {
            _log?.Invoke($"{m.DisplayName}: {ex.Message}; retrying in the extended session");
        }
        await t.RequestPositiveAsync(new byte[] { 0x10, 0x03 }, ct).ConfigureAwait(false);
        try { await t.ClearDtcsUdsAsync(ct: ct).ConfigureAwait(false); }
        finally
        {
            try { await t.RequestAsync(new byte[] { 0x10, 0x01 }, CancellationToken.None).ConfigureAwait(false); }
            catch (CommsException) { /* falls back by itself after the session timeout */ }
        }
        return true;
    }, ct);

    /// <summary>Snapshot (19 04) and extended data (19 06) stored with a fault. Values with a known layout are decoded, the rest is shown as hex.</summary>
    public async Task<FreezeFrame> ReadFreezeFrameAsync(ModuleDefinition m, Dtc dtc, CancellationToken ct = default)
    {
        if (m.IsKwp) return new FreezeFrame([]);
        byte[] code = [(byte)(dtc.Raw >> 16), (byte)(dtc.Raw >> 8), (byte)dtc.Raw];
        var lines = new List<string>();
        if (await TryReadAsync(m, [0x19, 0x04, .. code, 0xFF], ct).ConfigureAwait(false) is { } snapshot) DecodeSnapshot(snapshot, lines);
        if (await TryReadAsync(m, [0x19, 0x06, .. code, 0xFF], ct).ConfigureAwait(false) is { Length: > 6 } ext)
            lines.Add($"Extended data: {Hex.ToString(ext.AsSpan(6), spaced: true)}");
        return new FreezeFrame(lines);
    }

    private async Task<byte[]?> TryReadAsync(ModuleDefinition m, byte[] request, CancellationToken ct)
    {
        try { return await _bus.RunAsync(Patient(m), async t => await t.RequestPositiveAsync(request, ct).ConfigureAwait(false), ct).ConfigureAwait(false); }
        catch (NegativeResponseException ex) { _log?.Invoke($"{m.DisplayName}: {ex.Message}"); return null; }
    }

    /// <summary>59 04 dtc(3) status { record, count, { DID(2), data }* }*. DIDs carry no length, so decoding stops at the first unknown one.</summary>
    internal static void DecodeSnapshot(byte[] r, List<string> lines)
    {
        int i = 6;
        while (i + 2 <= r.Length)
        {
            int record = r[i], count = r[i + 1];
            i += 2;
            for (int n = 0; n < count; n++)
            {
                if (i + 2 > r.Length) return;
                ushort did = (ushort)(r[i] << 8 | r[i + 1]);
                var v = ObdValues.All.FirstOrDefault(x => x.Did == did);
                if (v is null || i + 2 + v.Bytes > r.Length)
                {
                    lines.Add($"Record {record}: {Hex.ToString(r.AsSpan(i), spaced: true)}");
                    return;
                }
                uint raw = 0;
                for (int b = 0; b < v.Bytes; b++) raw = raw << 8 | r[i + 2 + b];
                lines.Add($"{v.Name}: {v.Scale(raw).ToString(v.Format, CultureInfo.InvariantCulture)} {v.Unit}".TrimEnd());
                i += 2 + v.Bytes;
            }
        }
    }

    /// <summary>One-shot jobs wait the full timeout: a slow module (airbag behind the gateway) must not look like a missing one.</summary>
    private static EcuAddress Patient(ModuleDefinition m) => m.Bus with { FixedTiming = true };

    private Task<byte[]> SendAsync(ModuleDefinition m, byte[] request, CancellationToken ct, int timeoutMs) =>
        _bus.RunAsync(m.Bus with { ResponseTimeoutMs = timeoutMs, FixedTiming = true }, async t => await t.RequestAsync(request, ct).ConfigureAwait(false), ct);
}

/// <summary>Standard OBD values that UDS engine controllers mirror at F400 + PID, with the SAE J1979 scaling.</summary>
public static class ObdValues
{
    public static IReadOnlyList<LiveValue> All { get; } =
    [
        new(0xF40C, "Engine speed", "rpm", 2, DivideBy: 4),
        new(0xF40D, "Vehicle speed", "km/h", 1),
        new(0xF404, "Calculated engine load", "%", 1, 100, 0, 255, "0.0"),
        new(0xF405, "Coolant temperature", "°C", 1, Offset: -40),
        new(0xF45C, "Engine oil temperature", "°C", 1, Offset: -40),
        new(0xF40F, "Intake air temperature", "°C", 1, Offset: -40),
        new(0xF446, "Ambient air temperature", "°C", 1, Offset: -40),
        new(0xF40B, "Intake manifold pressure", "kPa", 1),
        new(0xF433, "Barometric pressure", "kPa", 1),
        new(0xF410, "Air mass flow", "g/s", 2, DivideBy: 100, Format: "0.00"),
        new(0xF411, "Throttle position", "%", 1, 100, 0, 255, "0.0"),
        new(0xF449, "Accelerator pedal position D", "%", 1, 100, 0, 255, "0.0"),
        new(0xF423, "Fuel rail pressure", "bar", 2, DivideBy: 10, Format: "0.0"),
        new(0xF406, "Short term fuel trim bank 1", "%", 1, 100, -100, 128, "0.0"),
        new(0xF407, "Long term fuel trim bank 1", "%", 1, 100, -100, 128, "0.0"),
        new(0xF40E, "Ignition timing advance", "°", 1, Offset: -64, DivideBy: 2, Format: "0.0"),
        new(0xF43C, "Catalyst temperature bank 1 sensor 1", "°C", 2, Offset: -40, DivideBy: 10, Format: "0.0"),
        new(0xF42F, "Fuel level", "%", 1, 100, 0, 255, "0.0"),
        new(0xF41F, "Run time since engine start", "s", 2),
        new(0xF442, "Control module voltage", "V", 2, DivideBy: 1000, Format: "0.00"),
    ];
}
