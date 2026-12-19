namespace Ddt4All.Comms.Elm;

/// <summary>
/// VW TP 2.0 on an ELM327-type adapter. The adapter only passes raw frames, so channel setup, sequence numbers and acknowledgements are
/// done here. The module expects each acknowledgement within about 100 ms. We therefore ask for a block size of 1 and tell the adapter how
/// many frames to wait for, so that it hands every frame over at once instead of waiting for silence.
/// </summary>
public sealed partial class ElmTransport
{
    private const int TpAnswerTimeoutMs = 400;
    /// <summary>Idle modules close the channel; after this much silence we open a new one rather than find out the slow way.</summary>
    private static readonly TimeSpan TpMaxIdle = TimeSpan.FromMilliseconds(800);

    private sealed class TpChannel
    {
        public uint Tx, Rx;
        public byte Address;
        public bool Bursts;
        public int TxSeq, RxSeq;
        public bool Closed;
    }

    private TpChannel? _tp;
    /// <summary>Modules that send several frames per acknowledgement although asked not to: for those we do wait for silence.</summary>
    private readonly HashSet<byte> _tpBursts = new();
    private bool _tpReady, _tpUserProtocol;

    private bool TpIsStale => _tp is null || _tp.Closed || _conn.IdleTime > TpMaxIdle;

    /// <summary>Opens the channel (setup on 200, parameters, session). Throws <see cref="EcuTimeoutException"/> when nobody has that address.</summary>
    private async ValueTask OpenTpAsync(EcuAddress e, CancellationToken ct)
    {
        if (e.FuncAddress is not byte addr) throw new ArgumentException("VW TP2.0 address without FuncAddress.", nameof(e));
        await CloseTpAsync(ct).ConfigureAwait(false);
        if (!_tpReady) await InitTpAsync(ct).ConfigureAwait(false);

        await AtOkAsync("ATSH 200", ct).ConfigureAwait(false);
        await AtOkAsync("ATCRA " + (VwTp.SetupId + addr).ToString("X3"), ct).ConfigureAwait(false);
        await TpTimeoutAsync(e.ResponseTimeoutMs > 0 ? e.ResponseTimeoutMs : 100, ct).ConfigureAwait(false);

        (uint Tx, uint Rx)? ids = null;
        for (int attempt = 0; attempt < (e.FixedTiming ? 4 : 2) && ids is null; attempt++)
        {
            var r = await TpSendAsync(VwTp.Setup(addr), 1, ct).ConfigureAwait(false);
            foreach (var f in r)
            {
                if (VwTp.IsRefusal(f)) throw new ProtocolException($"Module {addr:X2} refused the TP2.0 channel ({f[1]:X2}).");
                ids ??= VwTp.ParseSetup(f);
            }
        }
        if (ids is not { } id) throw new EcuTimeoutException($"No TP2.0 module at address {addr:X2}.");

        var ch = new TpChannel { Tx = id.Tx, Rx = id.Rx, Address = addr, Bursts = _tpBursts.Contains(addr) };
        await AtOkAsync("ATSH " + ch.Tx.ToString("X3"), ct).ConfigureAwait(false);
        await AtOkAsync("ATCRA " + ch.Rx.ToString("X3"), ct).ConfigureAwait(false);
        _tp = ch;
        await TpTimeoutAsync(ch.Bursts ? 80 : TpAnswerTimeoutMs, ct).ConfigureAwait(false);
        var p = await TpSendAsync(VwTp.Parameters(VwTp.ParametersRequest, ch.Bursts), 1, ct).ConfigureAwait(false);
        if (!p.Any(f => f[0] == VwTp.ParametersResponse)) { _tp = null; throw new ProtocolException($"Module {addr:X2} answered the TP2.0 setup, but not the parameters."); }

        if (!e.StartSession.IsEmpty)
        {
            // Some modules refuse the session but still answer identification and fault requests.
            try { await TpExchangeAsync(e.StartSession.ToArray(), ct).ConfigureAwait(false); }
            catch (CommsException ex) when (ex is not LinkClosedException) { _opt.Trace?.Invoke("# TP2.0 session: " + ex.Message); }
            if (_tp is null || _tp.Closed) throw new ProtocolException($"Module {addr:X2} closed the TP2.0 channel.");
        }
    }

    private async ValueTask InitTpAsync(CancellationToken ct)
    {
        await InitCanAsync(ct).ConfigureAwait(false);
        if (_cea) { await AtAsync("ATCEA", ct).ConfigureAwait(false); _cea = false; }
        await AtOkAsync("ATSP 6", ct).ConfigureAwait(false);
        // TP2.0 frames have their real length; by default the adapter would fill them up to 8 bytes.
        var v = await AtAsync("ATV1", ct).ConfigureAwait(false);
        if (!v.IsOk)
        {
            await AtOkAsync("ATPB C001", ct).ConfigureAwait(false);     // user protocol: 11-bit, variable length, 500 kbit/s
            await AtOkAsync("ATSP B", ct).ConfigureAwait(false);
            _tpUserProtocol = true;
        }
        await AtAsync("ATCAF0", ct).ConfigureAwait(false);
        await AtAsync("ATS0", ct).ConfigureAwait(false);
        await AtAsync("ATAL", ct).ConfigureAwait(false);
        await AtAsync("ATAT0", ct).ConfigureAwait(false);
        _tpReady = true;
        _tpTimeout = 0;
    }

    private int _tpTimeout;
    private async ValueTask TpTimeoutAsync(int ms, CancellationToken ct)
    {
        if (_tpTimeout == ms) return;
        await AtAsync("ATST " + Math.Clamp(ms / 4, 1, 255).ToString("X2"), ct).ConfigureAwait(false);
        _tpTimeout = ms;
    }

    /// <summary>Says goodbye to the module. Never fails: the module also gives up by itself.</summary>
    private async ValueTask CloseTpAsync(CancellationToken ct)
    {
        if (_tp is not { } ch) return;
        _tp = null;
        if (ch.Closed) return;
        try { await TpSendAsync([VwTp.Disconnect], 1, ct).ConfigureAwait(false); }
        catch (ElmErrorException) { }
        catch (EcuTimeoutException) { }
    }

    /// <summary>Puts back what other protocols rely on.</summary>
    private async ValueTask LeaveTpAsync(CancellationToken ct)
    {
        await CloseTpAsync(ct).ConfigureAwait(false);
        if (!_tpReady) return;
        if (!_tpUserProtocol) await AtAsync("ATV0", ct).ConfigureAwait(false);
        _tpReady = false; _tpUserProtocol = false; _canReady = false;
    }

    /// <summary>Sends one frame and returns what came back within the timeout, at most <paramref name="expect"/> frames. Silence is an empty list.</summary>
    private async ValueTask<List<byte[]>> TpSendAsync(byte[] frame, int expect, CancellationToken ct)
    {
        string hex = Hex.ToString(frame);
        if (hex.Length < 16 && _tp is not { Bursts: true }) hex += expect.ToString("X");
        var r = await _conn.SendLockedAsync(hex, RequestTimeout, ct).ConfigureAwait(false);
        if (r.TimedOut) throw new EcuTimeoutException("Adapter did not answer (TP2.0 frame).");
        if (r.Error is not null && r.Error != "NO DATA") throw new ElmErrorException(r.Error, "TP2.0 frame");
        return ParseFrames(r);
    }

    /// <summary>Sends a frame nobody answers (the last acknowledgement), without waiting for silence.</summary>
    private async ValueTask TpSendOnlyAsync(byte[] frame, CancellationToken ct)
    {
        await AtAsync("ATR0", ct).ConfigureAwait(false);
        try { await _conn.SendLockedAsync(Hex.ToString(frame), RequestTimeout, ct).ConfigureAwait(false); }
        finally
        {
            try { await AtAsync("ATR1", CancellationToken.None).ConfigureAwait(false); } catch { _conn.MarkDirty(); }
        }
    }

    private async ValueTask<byte[]> VwTpRequestAsync(EcuAddress ecu, byte[] req, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                if (TpIsStale) await OpenTpAsync(ecu, ct).ConfigureAwait(false);
                return await TpExchangeAsync(req, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (attempt == 0 && ex is EcuTimeoutException or ProtocolException && req[0] is not (0x14 or 0x2E or 0x31 or 0x3B))
            {
                // Lost a frame somewhere: the sequence numbers are gone, so start over on a new channel. Never for a request that changes something.
                _opt.Trace?.Invoke("# TP2.0: new channel after: " + ex.Message);
                await CloseTpAsync(ct).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask<byte[]> TpExchangeAsync(byte[] req, CancellationToken ct)
    {
        var ch = _tp ?? throw new EcuTimeoutException("No TP2.0 channel.");
        try
        {
            var inbox = new Queue<byte[]>();
            var frames = VwTp.Segment(req, ch.TxSeq);
            for (int i = 0; i < frames.Count; i++)
            {
                bool last = i == frames.Count - 1;
                // The last frame brings the acknowledgement and, right behind it, the first frame of the answer.
                foreach (var f in await TpSendAsync(frames[i], last ? 2 : 1, ct).ConfigureAwait(false)) inbox.Enqueue(f);
                ch.TxSeq = (ch.TxSeq + 1) & 0x0F;
                if (!last) await AwaitAckAsync(ch, inbox, ct).ConfigureAwait(false);
            }

            for (int pending = 0; ; pending++)
            {
                var message = await ReceiveMessageAsync(ch, inbox, req[0], pending > 0 || req[0] == 0x14 ? _opt.PendingTimeout : TimeSpan.FromMilliseconds(1500), ct).ConfigureAwait(false);
                if (!IsoTp.IsPending(message, req[0])) return message;
                if (pending >= _opt.MaxPendingResponses) throw new EcuTimeoutException("Too many 'response pending' messages.");
            }
        }
        catch (Exception ex) when (ex is EcuTimeoutException or ProtocolException or OperationCanceledException or ElmErrorException)
        {
            // Half a message may be under way. Do not continue on this channel.
            ch.Closed = ch.Closed || ex is OperationCanceledException;
            if (!ch.Closed && ex is not OperationCanceledException) await CloseTpAsync(ct).ConfigureAwait(false);
            throw;
        }
    }

    private async ValueTask AwaitAckAsync(TpChannel ch, Queue<byte[]> inbox, CancellationToken ct)
    {
        while (true)
        {
            if (inbox.Count == 0) throw new EcuTimeoutException("The module did not acknowledge a TP2.0 frame.");
            var f = inbox.Dequeue();
            if (await HandleControlAsync(ch, f, inbox, ct).ConfigureAwait(false)) continue;
            if (f[0] >> 4 == 0xB) return;
            if (f[0] >> 4 == 0x9) throw new ProtocolException("The module is not ready for more TP2.0 data.");
        }
    }

    /// <summary>Channel housekeeping by the module; true when the frame was one.</summary>
    private async ValueTask<bool> HandleControlAsync(TpChannel ch, byte[] f, Queue<byte[]> inbox, CancellationToken ct)
    {
        switch (f[0])
        {
            case VwTp.ChannelTest:
            case VwTp.ParametersRequest:
                foreach (var x in await TpSendAsync(VwTp.Parameters(VwTp.ParametersResponse, ch.Bursts), 1, ct).ConfigureAwait(false)) inbox.Enqueue(x);
                return true;
            case VwTp.ParametersResponse:
                return true;
            case VwTp.Disconnect:
                ch.Closed = true;
                throw new EcuTimeoutException("The module closed the TP2.0 channel.");
            default: return false;
        }
    }

    private async ValueTask<byte[]> ReceiveMessageAsync(TpChannel ch, Queue<byte[]> inbox, byte sid, TimeSpan firstFrame, CancellationToken ct)
    {
        var data = new List<byte>();
        int length = -1;
        while (true)
        {
            if (inbox.Count == 0)
            {
                // Slow answer, or the module is working on it ("response pending"): listen without sending.
                var wait = length < 0 ? firstFrame : TimeSpan.FromMilliseconds(500);
                var more = await WaitForFramesAsync(_ecu!, _ => true, ct, wait).ConfigureAwait(false);
                foreach (var x in more) inbox.Enqueue(x);
            }
            var f = inbox.Dequeue();
            int op = f[0] >> 4;
            if (await HandleControlAsync(ch, f, inbox, ct).ConfigureAwait(false)) continue;
            if (op == 0x9) throw new ProtocolException("The module is not ready for more TP2.0 data.");
            if (op > 3) continue;       // acknowledgement of our request

            int seq = f[0] & 0x0F;
            bool wantsAck = op <= 1, last = (op & 1) == 1;
            if (op == 2 && !ch.Bursts)
            {
                _tpBursts.Add(ch.Address);
                throw new ProtocolException("The module sends several TP2.0 frames at a time.");
            }
            if (seq != ch.RxSeq)
            {
                if (seq != ((ch.RxSeq - 1) & 0x0F)) throw new ProtocolException($"TP2.0 frame {seq:X} arrived instead of {ch.RxSeq:X}.");
                // Repeated because our acknowledgement came too late: acknowledge again, ignore the contents.
                if (wantsAck) foreach (var x in await TpSendAsync([(byte)(0xB0 | ch.RxSeq)], 1, ct).ConfigureAwait(false)) inbox.Enqueue(x);
                continue;
            }
            ch.RxSeq = (ch.RxSeq + 1) & 0x0F;
            int skip = 1;
            if (length < 0)
            {
                if (f.Length < 3) throw new ProtocolException("TP2.0 message without a length.");
                length = (f[1] & 0x7F) << 8 | f[2];
                skip = 3;
            }
            data.AddRange(f.AsSpan(skip));

            byte[] ack = [(byte)(0xB0 | ch.RxSeq)];
            if (last)
            {
                if (data.Count < length) throw new ProtocolException($"TP2.0 message has {data.Count} of {length} bytes.");
                var message = data.GetRange(0, length).ToArray();
                if (wantsAck)
                {
                    if (!IsoTp.IsPending(message, sid)) await TpSendOnlyAsync(ack, ct).ConfigureAwait(false);
                    else foreach (var x in await TpSendAsync(ack, 1, ct).ConfigureAwait(false)) inbox.Enqueue(x);
                }
                return message;
            }
            if (wantsAck) foreach (var x in await TpSendAsync(ack, 1, ct).ConfigureAwait(false)) inbox.Enqueue(x);
        }
    }
}
