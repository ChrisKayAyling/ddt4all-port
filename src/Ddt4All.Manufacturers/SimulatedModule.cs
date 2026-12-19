using System.Text;
using Ddt4All.Comms;
using Ddt4All.Comms.Simulation;

namespace Ddt4All.Manufacturers;

/// <summary>Scripted UDS control unit with a fault memory, shared by the VAG and BMW simulators.</summary>
internal sealed class SimulatedModule
{
    private readonly object _lock = new();
    private List<(uint Code, byte Status)> _dtcs;

    public SimulatedModule(params (uint Code, byte Status)[] dtcs)
    {
        _dtcs = dtcs.ToList();
        OnClear = _ => { Clear(); return [new EcuReply([0x54])]; };
        Script = new EcuScript { DefaultNegativeResponse = 0x11 };
        Script.On("3E", "7E00");
        Script.On("10", r =>
        {
            Session = r.Length > 1 ? r[1] : (byte)1;
            return [new EcuReply([0x50, Session, 0x00, 0x32, 0x01, 0xF4])];
        });
        Script.Negative("22", 0x31);
        Script.Negative("19", 0x12);
        Script.On("1902", r =>
        {
            byte mask = r.Length > 2 ? r[2] : (byte)0xFF;
            var answer = new List<byte> { 0x59, 0x02, 0xFF };
            lock (_lock)
                foreach (var (code, status) in _dtcs.Where(d => (d.Status & mask) != 0))
                    answer.AddRange([(byte)(code >> 16), (byte)(code >> 8), (byte)code, status]);
            return [new EcuReply(answer.ToArray())];
        });
        Script.On("14", r => OnClear(r));
    }

    public EcuScript Script { get; }
    public byte Session { get; private set; } = 1;
    /// <summary>Answer to service 14; the default clears and confirms.</summary>
    public Func<byte[], IReadOnlyList<EcuReply>> OnClear { get; set; }

    /// <summary>"Response pending", then the confirmation after a while (airbag units do this).</summary>
    public SimulatedModule SlowClear()
    {
        OnClear = _ => { Clear(); return [new EcuReply([0x7F, 0x14, 0x78]), new EcuReply([0x54], TimeSpan.FromMilliseconds(1500))]; };
        return this;
    }

    public void Clear() { lock (_lock) _dtcs = []; }

    public byte? StatusOf(uint code)
    {
        lock (_lock)
            foreach (var d in _dtcs) if (d.Code == code) return d.Status;
        return null;
    }

    public SimulatedModule Text(ushort did, string value) => Data(did, Encoding.ASCII.GetBytes(value));

    public SimulatedModule Data(ushort did, byte[] value)
    {
        byte[] answer = [0x62, (byte)(did >> 8), (byte)did, .. value];
        Script.On($"22{did:X4}", _ => [new EcuReply(answer)]);
        return this;
    }

    /// <summary>A value that moves a little with every read, so graphs look alive. <paramref name="raw"/> gets the read count.</summary>
    public SimulatedModule Moving(ushort did, int bytes, Func<int, double> raw)
    {
        int n = 0;
        Script.On($"22{did:X4}", _ =>
        {
            uint v = (uint)Math.Clamp(raw(n++), 0, bytes == 1 ? 0xFF : 0xFFFF);
            byte[] value = bytes == 1 ? [(byte)v] : [(byte)(v >> 8), (byte)v];
            return [new EcuReply([0x62, (byte)(did >> 8), (byte)did, .. value])];
        });
        return this;
    }
}
