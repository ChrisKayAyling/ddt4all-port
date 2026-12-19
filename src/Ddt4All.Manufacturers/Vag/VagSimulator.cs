using Ddt4All.Comms.Simulation;

namespace Ddt4All.Manufacturers.Vag;

/// <summary>A simulated car with twelve modules: made-up part numbers, faults, freeze frames and moving engine values.</summary>
public static class VagSimulator
{
    /// <summary>Not a real car.</summary>
    public const string Vin = "WVWZZZSIM00000001";

    public static SimulatedBus CreateBus()
    {
        var bus = new SimulatedBus();
        AddEngine(bus);
        Add(bus, "02", "0CW 000 000 B", "0002", "GSG DSG SIM", "EV_TCMSIM021")
            .Moving(0xF40D, 1, _ => 0).Moving(0xF442, 2, _ => 14050);
        Add(bus, "03", "5Q0 000 000 C", "0003", "ESC SIM", "EV_BrakeSIM", (0x403500, 0x08))
            .Moving(0x1800, 2, n => WheelSpeed(n, 0) * 10).Moving(0x1801, 2, n => WheelSpeed(n, 1) * 10)
            .Moving(0x1802, 2, n => WheelSpeed(n, 2) * 10).Moving(0x1803, 2, n => WheelSpeed(n, 3) * 10);
        Add(bus, "08", "5G0 000 000 D", "0004", "Climatronic SIM", "EV_ClimaSIM");
        Add(bus, "09", "5Q0 000 000 E", "0005", "BCM SIM", "EV_BCMSIM")
            .Data(0x0600, [0x00, 0x00, 0x08, 0x00, 0x20, 0x44, 0x00, 0x00, 0x01, 0x10]);
        Add(bus, "15", "5Q0 000 000 F", "0006", "Airbag SIM", "EV_AirbagSIM", (0x9B1213, 0x08)).SlowClear();
        Add(bus, "17", "5G1 000 000 G", "0007", "KOMBI SIM", "EV_DashSIM");
        Add(bus, "19", "5Q0 000 000 H", "0008", "Gateway SIM", "EV_GatewaySIM", (0xC10000, 0x28));
        Add(bus, "42", "5Q4 000 000 J", "0009", "Door FS SIM", "EV_DoorDriverSIM");
        Add(bus, "44", "5Q0 000 000 L", "0011", "EPS SIM", "EV_SteerSIM");
        // The passenger door only clears in the extended session, like some real units.
        var door = Add(bus, "52", "5Q4 000 000 K", "0010", "Door BFS SIM", "EV_DoorPassengerSIM", (0x9A0011, 0x09));
        var clear = door.OnClear;
        door.OnClear = r => door.Session == 3 ? clear(r) : [new EcuReply([0x7F, 0x14, 0x7F])];
        Add(bus, "5F", "5G0 000 000 M", "0012", "Infotainment SIM", "EV_MUSIM");
        return bus;
    }

    /// <summary>
    /// An older car (Passat B6/B7 style): comfort units speak UDS, while engine, ABS and others are only reachable over TP2.0 and the gearbox
    /// over KWP2000 on ISO-TP.
    /// </summary>
    public static SimulatedBus CreateOlderBus()
    {
        var bus = new SimulatedBus();
        Add(bus, "08", "3AA 000 000 D", "0004", "Climatronic SIM", "EV_ClimaSIM");
        Add(bus, "42", "3AA 000 000 J", "0009", "Door FS SIM", "EV_DoorDriverSIM");
        bus.Add(new FakeCanEcu("gearbox", 0x7E1, 0x7E9, KwpScript("02E000000B  ", "1002", "GSG DSG SIM", "5800").Silent("3E")));
        bus.Add(new FakeVwTpEcu("engine", 0x01, KwpScript("03L000000A  ", "1001", "R4 2,0L SIM", "5802" + "41A460" + "412B20")
            .Block(1, n => [0x01, 40, (byte)(106 + n % 4), 0x05, 10, 188, 0x06, 100, 141, 0x17, 64, 80])));
        bus.Add(new FakeVwTpEcu("ABS", 0x03, KwpScript("3C0000000C  ", "1003", "ESP SIM", "5801" + "011B64")
            .Block(1, WheelSpeedBlock)));
        bus.Add(new FakeVwTpEcu("gateway", 0x1F, KwpScript("3C0000000H  ", "1004", "Gateway SIM", "5800")));
        bus.Add(new FakeVwTpEcu("tow bar", 0x2A, KwpScript("1K0000000T  ", "1005", "Towbar SIM", "5800")));
        return bus;
    }

    /// <summary>Gentle driving up to about 50 km/h; in the bends the outer wheels turn a little faster.</summary>
    private static double WheelSpeed(int n, int wheel) =>
        Math.Max(0, 25 - 25 * Math.Cos(n / 12.0)) * (1 + (wheel % 2 == 0 ? 1 : -1) * 0.04 * Math.Sin(n / 5.0));

    private static byte[] WheelSpeedBlock(int n) =>
        Enumerable.Range(0, 4).SelectMany(w => new byte[] { 0x07, 25, (byte)Math.Round(WheelSpeed(n, w) * 4) }).ToArray();

    /// <summary>A measuring block whose fields depend on how often it was read.</summary>
    private static EcuScript Block(this EcuScript s, byte block, Func<int, byte[]> fields)
    {
        int n = 0;
        return s.On($"21{block:X2}", _ => [new EcuReply([0x61, block, .. fields(n++)])]);
    }

    /// <summary>Fault memory that 14 FF 00 empties.</summary>
    private static EcuScript WithFaults(this EcuScript s, string answer) =>
        s.On("1802FF00", _ => [EcuReply.Of(answer)]).On("14FF00", _ => { answer = "5800"; return [EcuReply.Of("54FF00")]; });

    private static EcuScript KwpScript(string part, string software, string name, string dtcs) => new EcuScript { DefaultNegativeResponse = 0x11 }
        .On("1089", "5089")
        .On("1A9B", "5A9B" + Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(part + software)) + "00010203040506070809" + Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(name)))
        .WithFaults(dtcs);

    private static SimulatedModule Add(SimulatedBus bus, string key, string part, string software, string system, string odx, params (uint, byte)[] dtcs)
    {
        var m = ManufacturerRegistry.Get(ManufacturerId.Vag).FindModule(key)!;
        var ecu = new SimulatedModule(dtcs)
            .Text(0xF187, part).Text(0xF189, software).Text(0xF191, part).Text(0xF1A3, "H01").Text(0xF197, system)
            .Text(0xF18C, $"SIM-{key}-0001").Text(0xF190, Vin).Text(0xF19E, odx).Text(0xF1A2, "001001").Text(0xF17C, $"SIM-FAZIT-{key}")
            .Data(0xF186, [0x01]);
        bus.Add(new FakeCanEcu(m.Name, m.Bus.TxId, m.Bus.RxId, ecu.Script));
        return ecu;
    }

    private static void AddEngine(SimulatedBus bus)
    {
        var e = Add(bus, "01", "04E 000 000 A", "0001", "1.4l TSI SIM", "EV_ECMSIM011", (0x029900, 0x2F), (0x017100, 0x28), (0x201500, 0x24));
        e.Text(0xF1AD, "SIMA");
        e.Moving(0xF40C, 2, n => (850 + 60 * Math.Sin(n / 6.0)) * 4);   // rpm
        e.Moving(0xF40D, 1, _ => 0);                                    // standing
        e.Moving(0xF404, 1, n => 60 + 8 * Math.Sin(n / 5.0));
        e.Moving(0xF405, 1, n => 40 + Math.Min(90, 60 + n / 10.0));     // coolant warming up to 90 degrees
        e.Moving(0xF45C, 1, n => 40 + Math.Min(95, 55 + n / 12.0));
        e.Moving(0xF40F, 1, _ => 40 + 24);
        e.Moving(0xF446, 1, _ => 40 + 17);
        e.Moving(0xF40B, 1, n => 34 + 3 * Math.Sin(n / 4.0));
        e.Moving(0xF433, 1, _ => 101);
        e.Moving(0xF410, 2, n => 320 + 25 * Math.Sin(n / 4.0));
        e.Moving(0xF411, 1, n => 36 + 3 * Math.Sin(n / 5.0));
        e.Moving(0xF449, 1, _ => 37);
        e.Moving(0xF423, 2, n => 1000 + 40 * Math.Sin(n / 3.0));
        e.Moving(0xF406, 1, n => 128 + 4 * Math.Sin(n / 2.0));
        e.Moving(0xF407, 1, _ => 133);
        e.Moving(0xF40E, 1, n => 2 * (64 + 6 + 2 * Math.Sin(n / 3.0)));
        e.Moving(0xF42F, 1, _ => 140);
        e.Moving(0xF41F, 2, n => n);
        e.Moving(0xF442, 2, n => 14100 + 60 * Math.Sin(n / 7.0));

        // Freeze frame record 1: 2400 rpm, 87 km/h, coolant 91 degrees, 14.08 V. Extended data record 1: value 03.
        e.Script.On("1904", r => Stored(e, r, [0x01, 0x04, 0xF4, 0x0C, 0x25, 0x80, 0xF4, 0x0D, 0x57, 0xF4, 0x05, 0x83, 0xF4, 0x42, 0x37, 0x00]));
        e.Script.On("1906", r => Stored(e, r, [0x01, 0x03]));
    }

    private static IReadOnlyList<EcuReply> Stored(SimulatedModule m, byte[] r, byte[] data) =>
        r.Length >= 6 && m.StatusOf((uint)(r[2] << 16 | r[3] << 8 | r[4])) is { } status
            ? [new EcuReply([0x59, r[1], r[2], r[3], r[4], status, .. data])]
            : [new EcuReply([0x7F, 0x19, 0x31])];
}
