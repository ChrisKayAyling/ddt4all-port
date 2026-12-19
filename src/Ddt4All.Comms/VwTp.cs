namespace Ddt4All.Comms;

/// <summary>
/// VW transport protocol 2.0 (SAE J2819): carries KWP2000 over CAN on VW group cars from before UDS. A channel to a module is opened on
/// CAN id 200, after which both sides use the ids agreed in that exchange. Frame layouts: jazdw.net/tp20.
/// </summary>
public static class VwTp
{
    public const uint SetupId = 0x200;
    /// <summary>The CAN id we ask modules to answer on.</summary>
    public const uint TesterRxId = 0x300;

    public const byte ParametersRequest = 0xA0, ParametersResponse = 0xA1, ChannelTest = 0xA3, Break = 0xA4, Disconnect = 0xA8;

    /// <summary>Channel setup request, sent on 200. The module answers on 200 + its logical address.</summary>
    public static byte[] Setup(byte logicalAddress) =>
        [logicalAddress, 0xC0, 0x00, 0x10, (byte)(TesterRxId & 0xFF), (byte)(TesterRxId >> 8), 0x01];

    /// <summary>
    /// Our parameters: frames per acknowledgement, T1 (how long the module waits for one, 100 ms), T2 unused, T3 (5 ms between frames), T4 unused.
    /// With <paramref name="bursts"/>: 15 frames and 1 s, for modules that do not accept one frame at a time.
    /// </summary>
    public static byte[] Parameters(byte opcode, bool bursts) => bursts ? [opcode, 0x0F, 0xCA, 0xFF, 0x32, 0xFF] : [opcode, 0x01, 0x8A, 0xFF, 0x32, 0xFF];

    /// <summary>The id to send on and the id the module sends on, or null when <paramref name="f"/> is not a positive setup answer.</summary>
    public static (uint Tx, uint Rx)? ParseSetup(ReadOnlySpan<byte> f)
    {
        if (f.Length < 7 || f[1] != 0xD0 || (f[5] & 0xF0) != 0) return null;
        uint rx = (uint)((f[3] & 0x0F) << 8 | f[2]), tx = (uint)((f[5] & 0x0F) << 8 | f[4]);
        return tx == 0 ? null : (tx, rx == 0 ? TesterRxId : rx);
    }

    /// <summary>Setup refused: the module exists, but does not offer KWP2000 (D6) or is busy (D7, D8).</summary>
    public static bool IsRefusal(ReadOnlySpan<byte> f) => f.Length >= 2 && f[1] is >= 0xD6 and <= 0xD8;

    /// <summary>Data frames of a message. Every frame asks for an acknowledgement, which is slower but needs no timing between them.</summary>
    public static List<byte[]> Segment(ReadOnlySpan<byte> message, int firstSequence)
    {
        byte[] all = [(byte)(message.Length >> 8), (byte)message.Length, .. message];
        var frames = new List<byte[]>();
        for (int pos = 0, seq = firstSequence; pos < all.Length; pos += 7, seq++)
        {
            int n = Math.Min(7, all.Length - pos);
            bool last = pos + n == all.Length;
            frames.Add([(byte)((last ? 0x10 : 0x00) | (seq & 0x0F)), .. all.AsSpan(pos, n)]);
        }
        return frames;
    }
}
