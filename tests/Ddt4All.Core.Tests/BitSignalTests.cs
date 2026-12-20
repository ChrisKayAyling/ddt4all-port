using Ddt4All.Core.Codec;
using Ddt4All.Core.Ecu;
using Ddt4All.Core.Loading;

namespace Ddt4All.Core.Tests;

public class BitSignalTests
{
    [Fact]
    public void Survives_json()
    {
        var signal = new BitSignal(3, 13, true, false, 0.5, 4, -40, -100, 200, null, 190);
        var data = new EcuData { Name = "x", BitsCount = 13, BytesCount = 2, Scaled = true, Signal = signal };
        data.AddListItem(1, "One");
        var ecu = new EcuFile { EcuName = "t" };
        ecu.Data.Add(data);
        var back = EcuJsonLoader.LoadFromString(EcuJsonDumper.Dump(ecu)).GetData("x")!;
        Assert.Equal(signal, back.Signal);
    }

    [Fact]
    public void Is_read_only_in_definitions()
    {
        var data = new EcuData { Name = "x", BitsCount = 8, BytesCount = 1, Signal = new BitSignal(0, 8, false, false, Flag: true) };
        data.AddListItem(0, "No"); data.AddListItem(1, "Yes");
        Assert.Equal("Yes", data.GetDisplayValue(new byte[] { 0x62, 0, 1, 7 }, new DataItem("x", 4), ByteOrder.Big));
        Assert.Equal("No", data.GetDisplayValue(new byte[] { 0x62, 0, 1, 0 }, new DataItem("x", 4), ByteOrder.Big));
    }
}
