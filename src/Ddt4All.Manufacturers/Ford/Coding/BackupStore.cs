using System.Globalization;
using System.Text.Json;
using Ddt4All.Comms;

namespace Ddt4All.Manufacturers.Ford.Coding;

public enum FordBus { HsCan, MsCan }

/// <summary>The value of a data identifier before it was changed. Same file format as FordDiag, whose backups can be used too.</summary>
public sealed record DidBackup(DateTimeOffset Time, string Module, uint RequestId, FordBus Bus, string Did, string Hex)
{
    /// <summary>The module the value came from, on the bus it was read on.</summary>
    public ModuleDefinition Definition => FordModules.Get(RequestId, Bus == FordBus.MsCan);
}

/// <summary>Writes a JSON snapshot of a DID value before it is changed, so it can be restored.</summary>
public sealed class BackupStore(string directory)
{
    public string Directory => directory;

    public string Save(ModuleDefinition module, ushort did, byte[] value)
    {
        System.IO.Directory.CreateDirectory(directory);
        var now = DateTimeOffset.Now;
        var abbrev = FordModules.Abbrev(module.Bus.TxId);
        var stem = Path.Combine(directory, $"{now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}_{abbrev}_{did:X4}");
        var path = stem + ".json";
        for (int n = 2; File.Exists(path); n++) path = $"{stem}_{n}.json";        // never overwrite a backup
        var b = new DidBackup(now, abbrev, module.Bus.TxId, module.IsMsCan() ? FordBus.MsCan : FordBus.HsCan, did.ToString("X4"), Comms.Hex.ToString(value, true));
        File.WriteAllText(path, JsonSerializer.Serialize(b, FordBackupJsonContext.Default.DidBackup));
        return path;
    }

    public static DidBackup Load(string path) =>
        JsonSerializer.Deserialize(File.ReadAllText(path), FordBackupJsonContext.Default.DidBackup) ?? throw new InvalidDataException("Empty backup file.");
}
