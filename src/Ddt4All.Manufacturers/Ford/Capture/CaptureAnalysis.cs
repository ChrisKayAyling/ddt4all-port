using System.Text.Json;
using Ddt4All.Comms;
using Ddt4All.Manufacturers.Ford.Coding;
using Ddt4All.Manufacturers.Ford.Service;

namespace Ddt4All.Manufacturers.Ford.Capture;

public sealed record CaptureSummary(int Exchanges, int Failed, IReadOnlyList<(uint Module, int Count)> Modules, IReadOnlyDictionary<string, int> Services,
    string? Vin, bool SecurityAccess, bool Programming, int Writes);

public sealed record DidSample(uint Module, ushort Did, int Length, int Count, IReadOnlyList<string> Samples);

public static class CaptureAnalysis
{
    public static CaptureSummary Summarize(DecodedCapture c)
    {
        var x = c.Exchanges;
        var mods = x.GroupBy(e => e.TxId).Select(g => (g.Key, g.Count())).OrderByDescending(m => m.Item2).ToList();
        var services = x.GroupBy(e => UdsAnnotator.ServiceName(e.Service)).ToDictionary(g => g.Key, g => g.Count());
        return new CaptureSummary(x.Count, x.Count(e => e.Response is null || e.Negative), mods, services, FindVin(c),
            x.Any(UdsAnnotator.IsSecurity), x.Any(UdsAnnotator.IsProgramming), x.Count(e => e.Positive && e.Service is 0x2E or 0x2F or 0x31));
    }

    public static string? FindVin(DecodedCapture c)
    {
        foreach (var e in c.Exchanges.Where(e => e.Request.Length == 3 && e.Request[0] == 0x22 && e.Request[1] == 0xF1 && e.Request[2] == 0x90 && e.Response is { Length: 20 }))
        {
            var s = System.Text.Encoding.ASCII.GetString(e.Response!, 3, 17);
            if (s.All(char.IsAsciiLetterOrDigit)) return s;
        }
        return null;
    }

    /// <summary>The exchanges between two markers (segment 0 is everything before the first marker).</summary>
    public static IReadOnlyList<UdsExchange> Segment(DecodedCapture c, int segment) => c.Exchanges.Where(e => e.Segment == segment).ToList();

    public static IEnumerable<DidSample> DidInventory(DecodedCapture c) =>
        c.Exchanges.Where(e => e.Request.Length == 3 && e.Request[0] == 0x22 && e.Response is { Length: > 3 } r && r[0] == 0x62)
            .GroupBy(e => (e.TxId, Did: (ushort)(e.Request[1] << 8 | e.Request[2])))
            .Select(g => new DidSample(g.Key.TxId, g.Key.Did, g.First().Response!.Length - 3, g.Count(),
                g.Select(e => Hex.ToString(e.Response.AsSpan(3), true)).Distinct().Take(4).ToList()))
            .OrderBy(d => d.Module).ThenBy(d => d.Did);

    /// <summary>Configuration blocks (DE00...) that the captured program read or wrote, newest value per block.</summary>
    public static AsBuiltImage AsBuiltFrom(DecodedCapture c, uint module)
    {
        var img = new AsBuiltImage { Module = module };
        foreach (var e in c.Exchanges.Where(e => e.TxId == module))
        {
            if (e.Request.Length == 3 && e.Request[0] == 0x22 && e.Request[1] == 0xDE && e.Response is { Length: > 3 } r && r[0] == 0x62)
                img.Blocks[e.Request[2] + 1] = r.AsSpan(3).ToArray();
            else if (e.Request.Length > 3 && e.Request[0] == 0x2E && e.Request[1] == 0xDE && e.Positive)
                img.Blocks[e.Request[2] + 1] = e.Request.AsSpan(3).ToArray();
        }
        return img;
    }

    /// <summary>
    /// Drafts a procedure from the exchanges of one section of a capture. Tester present, reads and failed requests are left out; a
    /// closing session request and output-control hand-backs become cleanup steps; long gaps become hold times.
    /// </summary>
    public static Procedure BuildProcedure(IReadOnlyList<UdsExchange> segment, string name, string? vin = null, ProcedureKind kind = ProcedureKind.Service)
    {
        var interesting = segment.Where(e => e.Service is 0x10 or 0x11 or 0x14 or 0x27 or 0x28 or 0x2E or 0x2F or 0x31 or 0x85 or 0x3D or 0x08 && e.Positive).ToList();
        if (interesting.Count == 0) throw new InvalidOperationException("No service, routine or output-control requests in this section.");
        uint module = interesting.GroupBy(e => e.TxId).OrderByDescending(g => g.Count(x => x.Service is 0x2E or 0x2F or 0x31)).First().Key;
        var mine = interesting.Where(e => e.TxId == module).ToList();

        var warnings = new List<string>();
        if (mine.Any(UdsAnnotator.IsSecurity)) warnings.Add("The captured run used security access (0x27). The key depends on a seed that changes every time, so the steps after it will probably be refused. This tool cannot calculate keys.");
        if (mine.Any(UdsAnnotator.IsProgramming)) warnings.Add("The capture contains programming (flashing) requests. Do not replay them.");
        if (mine.Any(e => e.Service == 0x2E)) warnings.Add("This procedure writes data identifiers. Make a backup first.");

        var steps = new List<ProcedureStep>();
        var cleanup = new List<ProcedureStep>();
        for (int i = 0; i < mine.Count; i++)
        {
            var e = mine[i];
            if (e.Service == 0x27) continue;
            double gap = i + 1 < mine.Count ? mine[i + 1].Seconds - e.Seconds : 0;
            bool isReturn = e.Service == 0x2F && e.Request.Length >= 4 && e.Request[3] == 0x00;
            bool isDefaultSession = e.Service == 0x10 && e.Request.Length > 1 && e.Request[1] == 0x01;
            var step = new ProcedureStep(e.RequestHex, ExpectFor(e), UdsAnnotator.Describe(e).Split(" → ")[0], gap >= 1.5 && !isReturn ? Math.Round(gap) : 0);
            if (isReturn || isDefaultSession && i == mine.Count - 1 || isDefaultSession && cleanup.Count > 0) cleanup.Add(step);
            else if (cleanup.Count > 0) cleanup.Add(step);
            else steps.Add(step);
        }
        // anything after the first hand-back belongs to the cleanup; make sure a default-session request is last
        var m = FordModules.Abbrev(module);
        string id = "captured-" + new string(name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
        return new Procedure
        {
            Id = id, Name = name, Kind = kind, Category = "Captured", Module = module,
            Description = $"Recorded from a real run on module {m} ({module:X3}){(vin is null ? "" : $", VIN {vin}")}. Check each step before replaying it.",
            Warnings = warnings, Steps = steps, Cleanup = cleanup,
            Conditions = new[] { "Same vehicle type as the capture", "Battery charger connected" },
            Source = $"Captured on {DateTime.Now:yyyy-MM-dd}", Confidence = "captured",
        };
    }

    private static string? ExpectFor(UdsExchange e)
    {
        if (e.Response is not { Length: > 0 } r) return null;
        int n = e.Service switch { 0x31 => 4, 0x2F => 4, 0x2E => 3, 0x10 or 0x11 or 0x28 or 0x85 => 2, _ => 1 };
        return Hex.ToString(r.AsSpan(0, Math.Min(n, r.Length)), true);
    }

    // ---- files

    private static string Json(Action<Utf8JsonWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true })) write(w);
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>A file for the user's "service" folder, see <see cref="ProcedureLibrary.ParseJson"/>.</summary>
    public static string ToJson(IEnumerable<Procedure> procedures) => Json(w =>
    {
        void Text(string name, string? value) { if (value is not null) w.WriteString(name, value); }
        void Texts(string name, IEnumerable<string> values)
        {
            w.WriteStartArray(name);
            foreach (var v in values) w.WriteStringValue(v);
            w.WriteEndArray();
        }
        void Steps(string name, IEnumerable<ProcedureStep> steps)
        {
            w.WriteStartArray(name);
            foreach (var s in steps)
            {
                w.WriteStartObject();
                w.WriteString("hex", s.Hex);
                Text("expect", s.Expect);
                w.WriteString("desc", s.Description);
                if (s.HoldSeconds > 0) w.WriteNumber("hold", s.HoldSeconds);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        w.WriteStartObject();
        w.WriteStartArray("procedures");
        foreach (var p in procedures)
        {
            w.WriteStartObject();
            w.WriteString("id", p.Id); w.WriteString("name", p.Name); w.WriteString("kind", p.Kind == ProcedureKind.OutputTest ? "outputTest" : "service");
            w.WriteString("category", p.Category); Text("module", p.Module?.ToString("X3")); w.WriteString("description", p.Description);
            Texts("conditions", p.Conditions); Texts("warnings", p.Warnings); Texts("manual", p.Manual);
            Steps("steps", p.Steps); Steps("cleanup", p.Cleanup);
            Text("source", p.Source); w.WriteString("confidence", p.Confidence); w.WriteNumber("minVoltage", p.MinVoltage);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    });

    /// <summary>A vehicle model file made of the DIDs seen in a capture: lengths are real, scaling is unknown and must be filled in.</summary>
    public static string PidSetDraft(DecodedCapture c, string name) => Json(w =>
    {
        w.WriteStartObject();
        w.WriteString("id", "captured-" + name); w.WriteString("name", name); w.WriteString("repo", "Ford"); w.WriteString("source", "captured"); w.WriteString("license", "yours");
        w.WriteStartArray("commands");
        foreach (var d in DidInventory(c))
        {
            w.WriteStartObject();
            w.WriteString("hdr", d.Module.ToString("X3")); w.WriteString("did", d.Did.ToString("X4")); w.WriteNumber("freq", 5);
            w.WriteStartArray("signals");
            w.WriteStartObject();
            w.WriteString("id", $"{d.Module:X3}_{d.Did:X4}"); w.WriteString("name", $"DID {d.Did:X4} ({FordModules.Abbrev(d.Module)})");
            w.WriteNumber("len", d.Length * 8); w.WriteNumber("max", Math.Pow(2, Math.Min(d.Length * 8, 31)) - 1); w.WriteString("unit", "scalar");
            w.WriteString("note", "Scaling unknown. Samples: " + string.Join(" | ", d.Samples));
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    });
}
