using System.Text.Json;
using Ddt4All.Comms.Diagnostics;

namespace Ddt4All.Manufacturers;

/// <summary>Fault texts keyed by 6-digit hex code ("480A14") or SAE code ("P0299"). Lookups try the exact code first.</summary>
public sealed class DtcDescriptions
{
    public static DtcDescriptions Empty { get; } = new(new Dictionary<string, string>());
    private static readonly Lazy<DtcDescriptions> LazySae = new(() => FromResource("dtc-generic.json").With(FromResource("dtc-sae.json")));
    private static readonly Lazy<DtcDescriptions> LazyVag = new(() => Sae.With(FromResource("dtc-vag.json")));
    private static readonly Lazy<DtcDescriptions> LazyFailureTypes = new(() => FromResource("dtc-failure-types.json"));
    private readonly IReadOnlyDictionary<string, string> _map;

    private DtcDescriptions(IReadOnlyDictionary<string, string> map) => _map = map;

    /// <summary>Generic SAE J2012 / ISO 15031-6 codes, the same for every maker.</summary>
    public static DtcDescriptions Sae => LazySae.Value;
    /// <summary>The generic codes, VW's P1xxx and the five-digit numbers of older units ("00283").</summary>
    public static DtcDescriptions Vag => LazyVag.Value;
    public int Count => _map.Count;
    public string Find(string key) => _map.TryGetValue(key, out var t) ? t : "";

    public string Describe(Dtc dtc)
    {
        if (_map.TryGetValue(dtc.Raw.ToString(dtc.Length == 3 ? "X6" : "X4"), out var exact) || _map.TryGetValue(dtc.Text, out exact)) return exact;
        if (!_map.TryGetValue(dtc.Text[..5], out var text)) return "";
        var failure = dtc.Length == 3 ? FailureType((byte)dtc.Raw) : "";
        return failure.Length == 0 ? text : $"{text} - {failure}";
    }

    /// <summary>SAE J2012-DA failure type byte (third DTC byte) in words, "" for 00 / unknown.</summary>
    public static string FailureType(byte b) => LazyFailureTypes.Value._map.TryGetValue(b.ToString("X2"), out var t) ? t : "";

    /// <summary>A table where <paramref name="other"/> wins over this one.</summary>
    public DtcDescriptions With(DtcDescriptions other)
    {
        if (other._map.Count == 0) return this;
        var map = new Dictionary<string, string>(_map, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in other._map) map[kv.Key] = kv.Value;
        return new DtcDescriptions(map);
    }

    /// <summary>Flat JSON object; keys starting with "_" are comments. A missing or broken file gives an empty table.</summary>
    public static DtcDescriptions FromFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Empty;
        try { return Parse(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return Empty; }
    }

    internal static DtcDescriptions Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in doc.RootElement.EnumerateObject())
            if (!p.Name.StartsWith('_') && p.Value.ValueKind == JsonValueKind.String) map[p.Name.Trim()] = p.Value.GetString() ?? "";
        return new DtcDescriptions(map);
    }

    private static DtcDescriptions FromResource(string name)
    {
        using var s = typeof(DtcDescriptions).Assembly.GetManifestResourceStream("Ddt4All.Manufacturers.Data." + name)
                      ?? throw new InvalidOperationException($"Missing resource {name}");
        using var r = new StreamReader(s);
        return Parse(r.ReadToEnd());
    }
}
