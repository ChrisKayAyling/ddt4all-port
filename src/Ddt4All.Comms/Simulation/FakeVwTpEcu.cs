namespace Ddt4All.Comms.Simulation;

/// <summary>Scripted VW TP2.0 module (KWP2000 over CAN): channel setup on 200, acknowledgements, block size, channel test and disconnect.</summary>
public sealed class FakeVwTpEcu : ISimulatedEcu
{
    private readonly object _lock = new();
    private readonly uint _listen;
    private readonly List<byte> _in = new();
    private readonly Queue<(byte[] Payload, TimeSpan Delay)> _out = new();
    private byte[]? _sending;
    private int _pos, _txSeq, _rxSeq, _inBlock;
    private bool _open, _waitingForAck;
    private uint _answerId;
    private int _testerBlockSize = 15;

    public FakeVwTpEcu(string name, byte logicalAddress, EcuScript script)
    {
        Name = name; LogicalAddress = logicalAddress; Script = script; _listen = 0x740u + (uint)(logicalAddress & 0x1F);
    }

    public string Name { get; }
    public byte LogicalAddress { get; }
    public EcuScript Script { get; }
    public bool Offline { get; set; }
    /// <summary>Refuse channel setup with this opcode (D6..D8).</summary>
    public byte? RefuseSetup { get; set; }
    /// <summary>Send a channel test in front of every answer, which the tester has to answer first.</summary>
    public bool TestsChannel { get; set; }
    /// <summary>Sends this many frames per acknowledgement whatever the tester asked for.</summary>
    public int? FixedBlockSize { get; set; }
    /// <summary>Forget the channel without a word (idle timeout) before the next frame.</summary>
    public void DropChannel() { lock (_lock) _open = false; }
    public int ChannelsOpened { get; private set; }
    /// <summary>Protocol mistakes of the tester, such as a padded frame or a wrong sequence number.</summary>
    public List<string> Violations { get; } = new();
    public bool IsOpen { get { lock (_lock) return _open; } }

    public void OnFrame(BusFrame tx, Action<BusFrame> emit)
    {
        if (Offline || tx.Extended || tx.Data.Length == 0) return;
        lock (_lock)
        {
            if (tx.Id == VwTp.SetupId && tx.Data[0] == LogicalAddress) Setup(tx.Data, emit);
            else if (tx.Id == _listen && _open) Frame(tx.Data, emit);
        }
    }

    private void Setup(byte[] d, Action<BusFrame> emit)
    {
        if (d.Length != 7 || d[1] != 0xC0) { Violations.Add("setup " + Hex.ToString(d)); return; }
        uint id = VwTp.SetupId + LogicalAddress;
        if (RefuseSetup is byte no) { emit(new BusFrame(id, false, [0x00, no, 0x00, 0x10, 0x00, 0x10, 0x01])); return; }
        _open = true; ChannelsOpened++;
        _answerId = (uint)((d[5] & 0x0F) << 8 | d[4]);
        _txSeq = _rxSeq = _inBlock = 0; _in.Clear(); _out.Clear(); _sending = null; _waitingForAck = false;
        emit(new BusFrame(id, false, [0x00, 0xD0, d[4], d[5], (byte)_listen, (byte)(_listen >> 8), 0x01]));
    }

    private void Frame(byte[] d, Action<BusFrame> emit)
    {
        void Send(params byte[] f) => emit(new BusFrame(_answerId, false, f));
        switch (d[0])
        {
            case VwTp.ParametersRequest:
                if (d.Length != 6) Violations.Add("parameters " + Hex.ToString(d));
                if (d.Length > 1) _testerBlockSize = Math.Max(1, (int)d[1]);
                Send(VwTp.ParametersResponse, 0x0F, 0x8A, 0xFF, 0x4A, 0xFF);
                return;
            case VwTp.ParametersResponse: Pump(emit); return;
            case VwTp.ChannelTest: Send(VwTp.ParametersResponse, 0x0F, 0x8A, 0xFF, 0x4A, 0xFF); return;
            case VwTp.Disconnect: _open = false; Send(VwTp.Disconnect); return;
        }
        int op = d[0] >> 4, seq = d[0] & 0x0F;
        if (op == 0xB)
        {
            if (d.Length != 1) Violations.Add("acknowledgement " + Hex.ToString(d));
            if (seq != _txSeq) { Violations.Add($"acknowledged {seq:X}, expected {_txSeq:X}"); return; }
            _waitingForAck = false; _inBlock = 0;
            Pump(emit);
            return;
        }
        if (op > 3) { Violations.Add("frame " + Hex.ToString(d)); return; }
        if (seq != _rxSeq) { Violations.Add($"sequence {seq:X}, expected {_rxSeq:X}"); return; }
        _rxSeq = (_rxSeq + 1) & 0x0F;
        _in.AddRange(d.AsSpan(1));
        if (op <= 1) Send((byte)(0xB0 | _rxSeq));
        if ((op & 1) == 0) return;

        int length = _in.Count >= 2 ? _in[0] << 8 | _in[1] : -1;
        if (length != _in.Count - 2) { Violations.Add($"length {length}, got {_in.Count - 2}"); _in.Clear(); return; }
        var request = _in.Skip(2).ToArray();
        _in.Clear();
        foreach (var r in Script.Handle(request)) _out.Enqueue((r.Payload, r.Delay));
        if (TestsChannel && _out.Count > 0) { Send(VwTp.ChannelTest); return; }
        Pump(emit);
    }

    /// <summary>Sends until the tester owes an acknowledgement.</summary>
    private void Pump(Action<BusFrame> emit)
    {
        while (!_waitingForAck)
        {
            var delay = TimeSpan.Zero;
            if (_sending is null)
            {
                if (!_out.TryDequeue(out var next)) return;
                _sending = [(byte)(next.Payload.Length >> 8), (byte)next.Payload.Length, .. next.Payload];
                _pos = 0; _inBlock = 0; delay = next.Delay;
            }
            int n = Math.Min(7, _sending.Length - _pos);
            bool last = _pos + n == _sending.Length;
            bool ack = last || ++_inBlock >= (FixedBlockSize ?? _testerBlockSize);
            byte op = (byte)((last ? 0x10 : 0x00) | (ack ? 0x00 : 0x20));
            byte[] f = [(byte)(op | _txSeq), .. _sending.AsSpan(_pos, n)];
            _txSeq = (_txSeq + 1) & 0x0F;
            _pos += n;
            if (last) _sending = null;
            _waitingForAck = ack;
            emit(new BusFrame(_answerId, false, f, delay));
        }
    }
}
