using Ddt4All.Comms.Diagnostics;

namespace Ddt4All.Manufacturers;

/// <summary>KWP2000 as VW group units speak it: identification (1A 9B) and fault memory (18).</summary>
public static class Kwp
{
    /// <summary>Answer to 1A 9B: part number (12 characters), software version (4), coding and workshop data (10 bytes), then the unit's name.</summary>
    public const int PartLength = 12, SoftwareLength = 4, NameOffset = 26;

    /// <summary>Identification under the matching UDS identifiers, so that both kinds of module are displayed alike.</summary>
    public static Dictionary<ushort, string> ParseIdent(ReadOnlySpan<byte> response)
    {
        var result = new Dictionary<ushort, string>();
        if (response.Length < 3) return result;
        var d = response[2..];
        void Put(ushort did, ReadOnlySpan<byte> b) { if (ModuleDiagnostics.CleanAscii(b) is { Length: > 0 } s) result[did] = s; }
        Put(0xF187, d[..Math.Min(PartLength, d.Length)]);
        if (d.Length >= PartLength + SoftwareLength) Put(0xF189, d.Slice(PartLength, SoftwareLength));
        if (d.Length > NameOffset) Put(0xF197, d[NameOffset..]);
        return result;
    }

    /// <summary>58 count { code(2) status }*</summary>
    public static IReadOnlyList<Dtc> ParseDtcs(ReadOnlySpan<byte> r)
    {
        var list = new List<Dtc>();
        int count = r.Length > 1 ? r[1] : 0;
        for (int i = 2; list.Count < count && i + 2 < r.Length; i += 3) list.Add(new Dtc((uint)(r[i] << 8 | r[i + 1]), 2, r[i + 2]));
        return list;
    }

    /// <summary>ISO 14230-3 status: bits 6-5 = 11 means present now and stored, bit 7 the warning lamp.</summary>
    public static bool IsPresent(byte status) => (status & 0x60) == 0x60;
    public static bool HasWarningLamp(byte status) => (status & 0x80) != 0;

    /// <summary>
    /// The P-code of a powertrain unit: either directly in hex (0420) or in VW's decimal numbering, where 16384 is P0000, 17408 P1000
    /// and so on. Null when the number is neither.
    /// </summary>
    public static Dtc? ToPCode(Dtc d)
    {
        if (d.Length != 2) return null;
        if (d.Raw < 0x4000) return d;
        uint n = d.Raw - 16384;
        if (n >= 4096 || n % 1024 >= 1000) return null;
        uint code = n / 1024 * 1000 + n % 1024;
        return d with { Raw = Convert.ToUInt32(code.ToString("0000"), 16) };
    }
}
