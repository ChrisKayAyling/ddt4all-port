using System.Globalization;

namespace Ddt4All.Core.Codec;

/// <summary>
/// A value described the way the OBDb project does it (Ford module data): BitIndex counts bits from the most significant
/// bit of the record's first data byte, value = raw * Mul / Div + Add, clamped to [Min, Max] when Max &gt; Min; values at or beyond
/// NullMin / NullMax mean "no value". Unlike the DDT scaling this covers signed fields of any width, limits and missing values.
/// With Flag (yes/no, on/off) every value but 0 counts as 1.
/// </summary>
public sealed record BitSignal(int BitIndex, int Length, bool Signed = false, bool ByteSwapped = false, double Mul = 1, double Div = 1, double Add = 0,
    double? Min = null, double? Max = null, double? NullMin = null, double? NullMax = null, bool Flag = false)
{
    public const int MaxLength = 62;
    /// <summary>Data bytes needed to read the value.</summary>
    public int RequiredBytes => (BitIndex + Length + 7) / 8;

    /// <summary>The raw integer, or false when <paramref name="data"/> is too short.</summary>
    public bool TryGetRaw(ReadOnlySpan<byte> data, out long raw)
    {
        raw = 0;
        if (BitIndex < 0 || Length is <= 0 or > MaxLength || data.Length < RequiredBytes) return false;
        bool swap = ByteSwapped && Length > 8;
        int first = BitIndex / 8, count = (Length + 7) / 8;
        for (int i = BitIndex; i < BitIndex + Length; i++)
        {
            int b = i / 8;
            if (swap && b >= first && b < first + count) b = first + count - 1 - (b - first);
            raw = raw << 1 | (uint)(data[b] >> (7 - i % 8) & 1);
        }
        if (Signed && (raw & 1L << (Length - 1)) != 0) raw -= 1L << Length;
        return true;
    }

    /// <summary>The scaled value, or null when the raw value means "no value".</summary>
    public double? Scale(long raw)
    {
        double v = raw * Mul / Div + Add;
        if (Max is double max && max > (Min ?? 0)) v = Math.Max(Min ?? 0, Math.Min(v, max));
        if (NullMin is double nmin && v <= nmin + double.Epsilon) return null;
        if (NullMax is double nmax && v >= nmax - double.Epsilon) return null;
        return v;
    }

    /// <summary>Writes the raw value for <paramref name="value"/> into <paramref name="data"/> (simulators).</summary>
    public void Encode(Span<byte> data, double value)
    {
        long raw = (long)Math.Round((value - Add) * Div / Mul);
        if (Signed && raw < 0) raw += 1L << Length;
        raw &= (1L << Length) - 1;
        for (int i = 0; i < Length; i++)
        {
            int bit = (int)(raw >> (Length - 1 - i) & 1), pos = BitIndex + i;
            if (bit == 1) data[pos / 8] |= (byte)(1 << (7 - pos % 8)); else data[pos / 8] &= (byte)~(1 << (7 - pos % 8));
        }
        if (ByteSwapped && Length > 8) data.Slice(BitIndex / 8, (Length + 7) / 8).Reverse();
    }

    public static string FormatNumber(double v) =>
        v.ToString(Math.Abs(v) >= 1000 || v == Math.Floor(v) ? "0" : "0.##", CultureInfo.InvariantCulture);
}
