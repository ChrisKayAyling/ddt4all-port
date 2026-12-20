using System.Text.Json;
using System.Text.Json.Serialization;
using Ddt4All.Manufacturers.Ford.Coding;
using Ddt4All.Manufacturers.Ford.Live;
using Ddt4All.Manufacturers.Ford.Service;

namespace Ddt4All.Manufacturers.Ford;

/// <summary>Source-generated readers for the definition files (no reflection, so trimming stays possible).</summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(CodingDefinitionDto))]
[JsonSerializable(typeof(PidSetDto))]
[JsonSerializable(typeof(ProcedureFileDto))]
internal sealed partial class FordJsonContext : JsonSerializerContext;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(DidBackup))]
internal sealed partial class FordBackupJsonContext : JsonSerializerContext;

internal static class FordResources
{
    private const string Root = "Ddt4All.Manufacturers.Ford.";
    public static IEnumerable<string> Names(string folder) =>
        typeof(FordResources).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(Root + folder + ".", StringComparison.Ordinal)).Order(StringComparer.Ordinal);
    public static string Read(string name)
    {
        using var s = typeof(FordResources).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Missing resource {name}");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    /// <summary>The user's own *.json files; a broken one is reported and skipped.</summary>
    public static void ForEachUserFile(string? directory, Action<string>? warn, Action<string> read)
    {
        if (directory is null || !Directory.Exists(directory)) return;
        foreach (var f in Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal))
            try { read(File.ReadAllText(f)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { warn?.Invoke($"{Path.GetFileName(f)}: {ex.Message}"); }
    }
}
