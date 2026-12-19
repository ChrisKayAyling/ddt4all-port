using Ddt4All.Core.Codec;
using Ddt4All.Core.Ecu;

namespace Ddt4All.Core.Tests;

public class KwpMeasuringValueTests
{
    [Theory]
    [InlineData(0x01, 40, 106, 848, "rpm")]
    [InlineData(0x05, 10, 188, 88, "°C")]
    [InlineData(0x06, 100, 141, 14.1, "V")]
    [InlineData(0x07, 25, 208, 52, "km/h")]
    [InlineData(0x9E, 0x13, 0x88, 50, "km/h")]
    [InlineData(0x53, 0xFF, 0x9C, -1, "bar")]
    public void Decodes(byte formula, byte a, byte b, double value, string unit)
    {
        Assert.True(KwpMeasuringValue.TryDecode(formula, a, b, out var v, out var u));
        Assert.Equal(value, v, 6);
        Assert.Equal(unit, u);
    }

    [Theory]
    [InlineData(0x07, 25, 209, "52.25 km/h")]
    [InlineData(0x11, 0x4F, 0x4B, "OK")]
    [InlineData(0x10, 0x0F, 0x05, "----0101")]
    [InlineData(0xEE, 1, 2, "EE 01 02")]
    [InlineData(0x21, 0, 2, "21 00 02")]
    public void Formats(byte formula, byte a, byte b, string text) => Assert.Equal(text, KwpMeasuringValue.Format(formula, a, b));

    [Fact]
    public void Field_of_a_reply()
    {
        byte[] reply = [0x61, 0x01, 0x07, 25, 208, 0x05, 10, 188];
        var d = new EcuData { Name = "x", BytesCount = 3, BitsCount = 24, MeasuringValue = true, Unit = "km/h" };
        Assert.True(d.TryGetNumeric(reply, new DataItem("x", 3), ByteOrder.Big, out var v));
        Assert.Equal(52, v);
        Assert.False(d.TryGetNumeric(reply, new DataItem("x", 6), ByteOrder.Big, out _));     // a temperature is not a speed
        Assert.Equal("88 °C", d.GetDisplayValue(reply, new DataItem("x", 6), ByteOrder.Big));
        Assert.Null(d.GetDisplayValue(reply, new DataItem("x", 9), ByteOrder.Big));           // the unit sent fewer fields
    }
}
