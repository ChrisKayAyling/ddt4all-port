using System.Globalization;

namespace Ddt4All.Comms;

/// <summary>Diagnostic protocol / bus an ECU is reached over.</summary>
public enum EcuProtocol
{
    /// <summary>ISO 15765 CAN (ISO-TP). 11 or 29 bit identifiers.</summary>
    Can,
    /// <summary>KWP2000 (ISO 14230) with fast initialisation.</summary>
    Kwp2000Fast,
    /// <summary>KWP2000 (ISO 14230) with 5-baud slow initialisation.</summary>
    Kwp2000Slow,
    /// <summary>ISO 9141-2 / ISO8 5-baud initialisation.</summary>
    Iso8,
    /// <summary>VW group transport protocol 2.0: KWP2000 over CAN with a negotiated channel. <see cref="EcuAddress.FuncAddress"/> is the module's logical address.</summary>
    VwTp20,
    /// <summary>Diagnostics over IP (ISO 13400).</summary>
    DoIp,
}

/// <summary>CAN bit rate. <see cref="Default"/> means 500k unless the ECU description says otherwise.</summary>
public enum CanSpeed
{
    Default = 0,
    Kbps500 = 1,
    Kbps250 = 2,
    /// <summary>Try 250k first and fall back to 500k when the adapter reports CAN ERROR (Python "double BRP").</summary>
    Auto = 3,
    /// <summary>125k: Ford MS-CAN (OBD pins 3/11). Needs an adapter that can reach those pins (hardware switch, vLinker FS, OBDLink EX).</summary>
    Kbps125 = 4,
}

/// <summary>
/// Everything a transport needs to talk to one ECU. Independent of any Core type.
/// For CAN, <see cref="TxId"/> is the identifier the tester transmits on and <see cref="RxId"/> the ECU's reply identifier.
/// For KWP/ISO8, <see cref="FuncAddress"/> is the ECU's functional (K-line) address.
/// </summary>
public sealed record EcuAddress
{
    public string Name { get; init; } = "";
    public EcuProtocol Protocol { get; init; } = EcuProtocol.Can;
    public uint TxId { get; init; }
    public uint RxId { get; init; }
    /// <summary>True for 29-bit identifiers (inferred from 8 hex digits by <see cref="Can(string,string,string,CanSpeed)"/>).</summary>
    public bool Is29Bit { get; init; }
    /// <summary>ISO-TP extended addressing byte (ELM "ATCEA hh"), if the ECU uses it.</summary>
    public byte? ExtAddress { get; init; }
    /// <summary>
    /// Address byte the ECU puts in front of its own frames when it differs from <see cref="ExtAddress"/>: with BMW D-CAN the tester
    /// sends <c>[module] [PCI] ...</c> on 6F1 and module xx answers <c>[F1] [PCI] ...</c> on 6xx. Frames with another first byte are ignored.
    /// Null (default): the address byte of received frames is not checked.
    /// </summary>
    public byte? RxExtAddress { get; init; }
    /// <summary>Pads CAN frames sent to this ECU to 8 bytes (overrides <c>ElmOptions.PadByte</c>). Null: adapter setting.</summary>
    public byte? PadByte { get; init; }
    /// <summary>The longest the adapter waits for this ECU (ELM "ATST"). 0: adapter setting.</summary>
    public int ResponseTimeoutMs { get; init; }
    /// <summary>
    /// Always wait the full timeout (ELM "ATAT0") instead of letting the adapter shorten it to what it saw before (adaptive timing).
    /// Safe for slow modules, but slow: without a response count every exchange takes the whole timeout.
    /// </summary>
    public bool FixedTiming { get; init; }
    public byte? FuncAddress { get; init; }
    public CanSpeed Speed { get; init; }
    /// <summary>Optional diagnostic-session request (e.g. 10 C0) sent after addressing; re-sent after keep-alive silence.</summary>
    public ReadOnlyMemory<byte> StartSession { get; init; }

    /// <summary>Builds a CAN address from hex strings such as "7E0"/"7E8" or "18DA10F1"/"18DAF110".</summary>
    public static EcuAddress Can(string name, string txHex, string rxHex, CanSpeed speed = CanSpeed.Default)
    {
        txHex = txHex.Trim(); rxHex = rxHex.Trim();
        return new EcuAddress
        {
            Name = name,
            Protocol = EcuProtocol.Can,
            TxId = uint.Parse(txHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            RxId = uint.Parse(rxHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            Is29Bit = txHex.Length > 3 || rxHex.Length > 3,
            Speed = speed,
        };
    }

    /// <summary>Builds a K-line (KWP2000/ISO8) address from the ECU functional address, e.g. "7A".</summary>
    public static EcuAddress KLine(string name, EcuProtocol protocol, string funcAddrHex) => new()
    {
        Name = name,
        Protocol = protocol,
        FuncAddress = byte.Parse(funcAddrHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
    };

    /// <summary>Hex text of TX id (3 or 8 digits).</summary>
    public string TxHex => Is29Bit ? TxId.ToString("X8") : TxId.ToString("X3");
    public string RxHex => Is29Bit ? RxId.ToString("X8") : RxId.ToString("X3");
}
