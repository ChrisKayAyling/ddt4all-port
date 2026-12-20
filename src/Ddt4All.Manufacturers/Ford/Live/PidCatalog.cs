using System.Globalization;
using System.Text.Json;
using Ddt4All.Core.Codec;

namespace Ddt4All.Manufacturers.Ford.Live;

/// <summary>One value inside the answer to a service 22 request; see <see cref="BitSignal"/> for the arithmetic.</summary>
public sealed class PidSignal
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Group { get; init; } = "";
    public required BitSignal Codec { get; init; }
    /// <summary>Unit name of the source project, e.g. "celsius", "noyes".</summary>
    public string Unit { get; init; } = "";
    public IReadOnlyDictionary<long, string> Map { get; init; } = new Dictionary<long, string>();
    public string? Note { get; init; }

    private static readonly Dictionary<long, string> YesNo = new() { [0] = "No", [1] = "Yes" }, OnOff = new() { [0] = "Off", [1] = "On" };

    public ModelSignal ToModelSignal(ushort did) => new(did, Name, Group, PidUnits.Symbol(Unit), Codec, Map.Count > 0 ? Map : Unit switch { "noyes" => YesNo, "offon" => OnOff, _ => Map });
}

public static class PidUnits
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["celsius"] = "°C", ["fahrenheit"] = "°F", ["kilometers"] = "km", ["miles"] = "mi", ["kilometersPerHour"] = "km/h", ["milesPerHour"] = "mph",
        ["percent"] = "%", ["volts"] = "V", ["millivolts"] = "mV", ["amps"] = "A", ["kilopascal"] = "kPa", ["pascal"] = "Pa", ["bar"] = "bar", ["psi"] = "psi",
        ["rpm"] = "rpm", ["degrees"] = "°", ["seconds"] = "s", ["minutes"] = "min", ["hours"] = "h", ["milliseconds"] = "ms", ["liters"] = "L", ["gallons"] = "gal",
        ["newtonMeters"] = "Nm", ["watts"] = "W", ["kilowatts"] = "kW", ["kilowattHours"] = "kWh", ["gramsPerSecond"] = "g/s", ["lambda"] = "λ",
        ["g"] = "g", ["gravity"] = "g", ["noyes"] = "", ["offon"] = "", ["scalar"] = "", ["unknown"] = "", ["ratio"] = "", ["milliamps"] = "mA", ["kiloohms"] = "kΩ", ["ampereHours"] = "Ah", ["litersPerHour"] = "L/h", ["hertz"] = "Hz", ["ohms"] = "Ω", ["meters"] = "m", ["cc"] = "cc", ["ampHours"] = "Ah",
    };
    public static string Symbol(string unit) => Map.TryGetValue(unit, out var s) ? s : unit;
}

public sealed class PidCommand
{
    public uint Header { get; init; }
    public ushort Did { get; init; }
    public double FrequencySeconds { get; init; } = 5;
    public int? FromYear { get; init; }
    public int? ToYear { get; init; }
    /// <summary>Marked as unverified by the source project.</summary>
    public bool Experimental { get; init; }
    public IReadOnlyList<PidSignal> Signals { get; init; } = Array.Empty<PidSignal>();

    public int DataLength => Signals.Count == 0 ? 0 : Signals.Max(s => s.Codec.RequiredBytes);
    public bool AppliesTo(int? year) => year is not int y || (FromYear is not int f || y >= f) && (ToYear is not int t || y <= t);
}

/// <summary>The signals known for one vehicle model (optionally only for some model years).</summary>
public sealed class PidSet
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Repo { get; init; } = "";
    public string? Source { get; init; }
    public string? License { get; init; }
    public string? Attribution { get; init; }
    public int? FromYear { get; init; }
    public int? ToYear { get; init; }
    public IReadOnlyList<PidCommand> Commands { get; init; } = Array.Empty<PidCommand>();

    public override string ToString() => $"{Name}  ·  {SignalCount} values";
    public int SignalCount => Commands.Sum(c => c.Signals.Count);
    public bool AppliesTo(int? year) => year is not int y || (FromYear is not int f || y >= f) && (ToYear is not int t || y <= t);
    public IEnumerable<uint> Modules => Commands.Select(c => c.Header).Distinct().Order();
}

public static class PidCatalog
{
    private static readonly Lazy<IReadOnlyList<PidSet>> BuiltIn = new(() =>
    {
        return FordResources.Names("Pids").Select(n => FromJson(FordResources.Read(n))).ToArray();
    });

    /// <summary>One of the built-in sets, without reading all of them.</summary>
    public static PidSet? BuiltInSet(string id) =>
        FordResources.Names("Pids").FirstOrDefault(n => n.EndsWith("." + id + ".json", StringComparison.Ordinal)) is { } n ? FromJson(FordResources.Read(n)) : null;

    public static IReadOnlyList<PidSet> Load(string? userDirectory = null, Action<string>? warn = null)
    {
        var all = BuiltIn.Value.ToList();
        FordResources.ForEachUserFile(userDirectory, warn, json => { var d = FromJson(json); all.RemoveAll(x => x.Id == d.Id); all.Add(d); });
        return all;
    }

    /// <summary>
    /// Sets for a model, best first: the model's own sets (matching the year), then the generic Ford set.
    /// <paramref name="model"/> is as reported by the decoder ("F-150", "Mustang", "Focus").
    /// </summary>
    public static IReadOnlyList<PidSet> SetsFor(IReadOnlyList<PidSet> all, string? model, int? year)
    {
        string key = Norm(model);
        var own = key.Length == 0 ? new List<PidSet>() : all.Where(s => s.Repo.StartsWith("Ford-", StringComparison.Ordinal) && Norm(s.Repo[5..]) == key && s.AppliesTo(year))
            .OrderByDescending(s => s.FromYear.HasValue || s.ToYear.HasValue).ThenByDescending(s => s.SignalCount).ToList();
        var generic = all.Where(s => s.Repo == "Ford" && s.AppliesTo(year));
        return own.Concat(generic).ToList();
    }

    public static string Norm(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    public static PidSet FromJson(string json)
    {
        var d = JsonSerializer.Deserialize(json, FordJsonContext.Default.PidSetDto) ?? throw new InvalidDataException("Empty PID set.");
        if (d.Id.Length == 0 || d.Name.Length == 0) throw new InvalidDataException("A PID set needs an id and a name.");
        var cmds = new List<PidCommand>();
        foreach (var c in d.Commands)
        {
            if (!uint.TryParse(c.Hdr, NumberStyles.HexNumber, null, out var hdr) || !ushort.TryParse(c.Did, NumberStyles.HexNumber, null, out var did)) continue;
            var sigs = c.Signals.Where(s => s.Len is > 0 and <= BitSignal.MaxLength && s.Bix >= 0).Select(s => new PidSignal
            {
                Id = s.Id, Name = s.Name, Group = s.Group ?? "", Unit = s.Unit ?? "", Note = s.Note,
                Codec = new BitSignal(s.Bix, s.Len, s.Signed, s.Blsb, s.Mul ?? 1, s.Div is null or 0 ? 1 : s.Div.Value, s.Add ?? 0, s.Min, s.Max, s.NullMin, s.NullMax, s.Map is not { Count: > 0 } && s.Unit is ("noyes" or "offon")),
                Map = (s.Map ?? []).Where(kv => long.TryParse(kv.Key, out _)).ToDictionary(kv => long.Parse(kv.Key, CultureInfo.InvariantCulture), kv => kv.Value),
            }).ToList();
            if (sigs.Count > 0) cmds.Add(new PidCommand { Header = hdr, Did = did, FrequencySeconds = c.Freq, FromYear = c.From, ToYear = c.To, Experimental = c.Exp, Signals = sigs });
        }
        return new PidSet { Id = d.Id, Name = d.Name, Repo = d.Repo ?? "", Source = d.Source, License = d.License, Attribution = d.Attribution, FromYear = d.FromYear, ToYear = d.ToYear, Commands = cmds };
    }
}

// ---- files

internal sealed class PidSignalDto
{
    public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string? Group { get; set; }
    public int Len { get; set; } public int Bix { get; set; }
    public double? Mul { get; set; } public double? Div { get; set; } public double? Add { get; set; }
    public double? Min { get; set; } public double? Max { get; set; } public double? NullMin { get; set; } public double? NullMax { get; set; }
    public string? Unit { get; set; } public bool Signed { get; set; } public bool Blsb { get; set; }
    public Dictionary<string, string>? Map { get; set; } public string? Note { get; set; }
}

internal sealed class PidCommandDto
{
    public string Hdr { get; set; } = ""; public string Did { get; set; } = ""; public double Freq { get; set; } = 5;
    public int? From { get; set; } public int? To { get; set; } public bool Exp { get; set; }
    public List<PidSignalDto> Signals { get; set; } = new();
}

internal sealed class PidSetDto
{
    public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string? Repo { get; set; }
    public string? Source { get; set; } public string? License { get; set; } public string? Attribution { get; set; }
    public int? FromYear { get; set; } public int? ToYear { get; set; } public List<PidCommandDto> Commands { get; set; } = new();
}
