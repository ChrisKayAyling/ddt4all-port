using Ddt4All.Comms.Simulation;

namespace Ddt4All.Manufacturers.Bmw;

/// <summary>The simulated car of the Python tool: same modules, faults and quirks.</summary>
public static class BmwSimulator
{
    /// <summary>Not a real car.</summary>
    public const string Vin = "WBSJF0C50LCD12345";

    public static SimulatedBus CreateBus()
    {
        var bus = new SimulatedBus();
        // Airbag: slow to answer, so a scan with a short timeout misses it.
        Add(bus, 0x01, new SimulatedModule((0x930C21, 0x08)).SlowClear()).ResponseDelay = TimeSpan.FromMilliseconds(250);
        Add(bus, 0x10, new SimulatedModule().Text(0xF190, Vin));
        // 2A8E00 is inactive history: only the "history" read returns it.
        Add(bus, 0x12, new SimulatedModule((0x120308, 0x2F), (0x1F2D00, 0x08), (0x2A8D00, 0x09), (0x213601, 0x24), (0x2A8E00, 0x50)));
        Add(bus, 0x18, new SimulatedModule((0x420550, 0x08)));
        // Stability control: refuses in the default session; in the extended one it confirms, but the fault is still there and comes straight back.
        var dsc = new SimulatedModule((0x480A14, 0x09));
        dsc.OnClear = _ => dsc.Session == 3 ? [new EcuReply([0x54])] : [new EcuReply([0x7F, 0x14, 0x22])];
        Add(bus, 0x29, dsc);
        Add(bus, 0x30, new SimulatedModule());
        Add(bus, 0x40, new SimulatedModule((0x801C20, 0x08), (0x8040A4, 0x08)).Text(0xF190, Vin));
        Add(bus, 0x60, new SimulatedModule());
        Add(bus, 0x63, new SimulatedModule((0xB7F80A, 0x08)));
        Add(bus, 0x78, new SimulatedModule());
        return bus;
    }

    private static FakeCanEcu Add(SimulatedBus bus, byte address, SimulatedModule m)
    {
        var ecu = new FakeCanEcu($"BMW {address:X2}", 0x6F1, 0x600u + address, m.Script, extAddress: address) { ResponseExtAddress = 0xF1 };
        bus.Add(ecu);
        return ecu;
    }
}
