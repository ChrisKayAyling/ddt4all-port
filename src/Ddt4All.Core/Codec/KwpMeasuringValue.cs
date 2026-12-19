using System.Globalization;

namespace Ddt4All.Core.Codec;

/// <summary>
/// One field of a VW measuring block (KWP2000 service 21): a formula number and two bytes. The control unit itself says with the formula
/// what the value is, so the unit is only known after reading. Formulas as documented at blafusel.de and in KLineKWP1281Lib (GPL-3.0).
/// </summary>
public static class KwpMeasuringValue
{
    /// <summary>Numeric value and unit; false for texts, bit fields and unknown formulas.</summary>
    public static bool TryDecode(byte formula, byte a, byte b, out double value, out string unit)
    {
        double n = a, m = b;
        int word = a << 8 | b;                       // high byte first
        double signed = (short)word;
        (double V, string U)? r = formula switch
        {
            0x01 => (n * m * 0.2, "rpm"),
            0x02 => (n * m * 0.002, "%"),
            0x03 => (n * m * 0.002, "°"),
            0x04 => ((127 - m) * n * 0.01, "°"),
            0x05 => ((m - 100) * n * 0.1, "°C"),
            0x06 or 0x15 => (n * m * 0.001, "V"),
            0x07 => (n * m * 0.01, "km/h"),
            0x08 => (n * m * 0.1, ""),
            0x09 => ((m - 127) * n * 0.02, "°"),
            0x0B or 0x92 => (1 + (m - 128) * n * 0.0001, ""),
            0x0C => (n * m * 0.001, "Ω"),
            0x0D => ((m - 127) * n * 0.001, "mm"),
            0x0E => (n * m * 0.005, "bar"),
            0x0F or 0x89 => (n * m * 0.01, "ms"),
            0x12 => (n * m * 0.04, "mbar"),
            0x13 => (n * m * 0.01, "l"),
            0x14 => ((m - 128) * n / 128, "%"),
            0x16 => (n * m * 0.001, "ms"),
            0x17 => (n * m / 256, "%"),
            0x18 => (n * m * 0.001, "A"),
            0x19 or 0x96 => ((256 * m + n) / 180, "g/s"),
            0x1A => (m - n, "°C"),
            0x1B or 0x8F => ((m - 128) * n * 0.01, "°"),
            0x1C => (m - n, ""),
            0x1E => (n * m / 12, "°"),
            0x1F => (n * m / 2560, ""),
            0x21 when a != 0 => (m / n * 100, "%"),
            0x22 or 0x97 => ((m - 128) * n * 0.01, "kW"),
            0x23 or 0x90 => (n * m * 0.01, "l/h"),
            0x24 => (word * 10.0, "km"),
            0x31 or 0x98 => (n * m * 0.025, "mg/stroke"),
            0x32 when a != 0 => ((m - 128) * 100 / n, "mbar"),
            0x33 or 0x99 => ((m - 128) * n / 255, "mg/stroke"),
            0x34 => ((m - 50) * n * 0.02, "Nm"),
            0x35 => (((m - 128) * 256 + n) / 180, "g/s"),
            0x36 => (word, ""),
            0x37 => (n * m * 0.005, "s"),
            0x3C => (word * 0.01, "s"),
            0x40 => (m + n, "Ω"),
            0x41 => ((m - 127) * n * 0.01, "mm"),
            0x42 => (n * m / 512, "V"),
            0x43 => (signed * 2.5, "°"),
            0x44 => (signed * 0.1358, "°/s"),
            0x45 => (signed * 0.3255, "bar"),
            0x46 => (signed * 0.192, "m/s²"),
            0x47 => (n * m, "cm"),
            0x49 => (n * m * 0.01, "Ω"),
            0x51 => (signed * 0.04375, "°"),
            0x52 => (signed * 0.00981, "m/s²"),
            0x53 => (signed * 0.01, "bar"),
            0x54 => (signed * 0.0973, "m/s²"),
            0x55 => (signed * 0.002865, "°/s"),
            0x56 => (n * m * 0.1, "A"),
            0x57 => ((m - 128) * n * 0.1, "°/s"),
            0x58 => (n * m * 0.01, "kΩ"),
            0x59 => (word, "h"),
            0x5A => (n * m * 0.1, "kg"),
            0x5B => ((m - 128) * n * 0.1, "°"),
            0x5C => (n * m, "km"),
            0x5D => ((m - 128) * n * 0.001, "Nm"),
            0x5E => ((m - 128) * n * 0.1, "Nm"),
            0x60 => (n * m * 0.1, "mbar"),
            0x61 => ((m - n) * 5, "°C"),
            0x63 => (signed, ""),
            0x64 => (n * m * 0.1, "bar"),
            0x66 => (n * m * 0.1, "mm"),
            0x67 => (n + m * 0.05, "V"),
            0x69 => ((m - 128) * n * 0.01, "m"),
            0x6A => ((m - 128) * n * 0.1, "km/h"),
            0x70 => ((m - 128) * n * 0.001, "°"),
            0x71 => ((m - 128) * n * 0.01, ""),
            0x72 => ((m - 128) * n, "m"),
            0x73 => (signed, "W"),
            0x74 => (signed, "rpm"),
            0x75 => ((m - 64) * n * 0.01, "°C"),
            0x77 => (n * m * 0.01, "%"),
            0x7C => (n * m * 0.1, "mA"),
            0x80 => (n * m, "rpm"),
            0x81 => (n * m / 256, "%"),
            0x82 => (n * m / 2560, "A"),
            0x83 => (n * m * 0.5 - 30, "°"),
            0x84 => (n * m * 0.5, "°"),
            0x85 => (n * m / 256, "V"),
            0x86 => (n * m, "km/h"),
            0x87 => (n * m, ""),
            0x8A => (n * m * 0.001, "V"),
            0x94 => ((m - 128) * n * 0.25, "rpm"),
            0x95 => ((m - 100) * n * 0.1, "°C"),
            0x9A => (n * m, "°"),
            0x9B => (n * m * 0.01 - 90, "°"),
            0x9C => (word, "cm"),
            0x9D => (signed, "cm"),
            0x9E => (word * 0.01, "km/h"),
            0x9F => (((m - 127) * 256 + n) * 0.1, "°C"),
            0xA5 => (m * 256 + n - 32768, "mA"),
            0xA6 => (signed * 2.5, "°/s"),
            0xA7 => (n * m * 0.001, "mΩ"),
            0xA8 => (word * 0.01, "%"),
            0xB1 => (word - 32768, "Nm"),
            0xB4 => (n * m / 256, "kg/h"),
            _ => null,
        };
        (value, unit) = r ?? (0, "");
        return r is not null;
    }

    /// <summary>Display text with unit. Texts and formulas that are not known are shown as readable as possible, raw bytes at worst.</summary>
    public static string Format(byte formula, byte a, byte b)
    {
        if (TryDecode(formula, a, b, out var v, out var unit))
        {
            var number = v.ToString("0.###", CultureInfo.InvariantCulture);
            return unit.Length == 0 ? number : $"{number} {unit}";
        }
        return formula switch
        {
            0x10 or 0x88 => Bits(a, b),
            0x11 or 0x8E when a is >= 0x20 and < 0x7F && b is >= 0x20 and < 0x7F => $"{(char)a}{(char)b}",
            0x2C or 0xA3 => $"{a:00}:{b:00}",
            0x25 or 0x7B => $"text {a << 8 | b}",
            0xA1 => Convert.ToString(a, 2).PadLeft(8, '0') + " " + Convert.ToString(b, 2).PadLeft(8, '0'),
            _ => $"{formula:X2} {a:X2} {b:X2}",
        };
    }

    /// <summary>Switch positions: the first byte says which bits count.</summary>
    private static string Bits(byte mask, byte value) =>
        string.Concat(Enumerable.Range(0, 8).Select(i => 0x80 >> i).Select(bit => (mask & bit) == 0 ? '-' : (value & bit) != 0 ? '1' : '0'));
}
