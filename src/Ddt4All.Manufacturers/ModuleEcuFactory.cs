using Ddt4All.Core.Ecu;
using Ddt4All.Core.Layout;

namespace Ddt4All.Manufacturers;

/// <summary>
/// Describes a module as an ordinary ECU definition (requests, data, screens), so Screens, Requests, Graphs and the other pages
/// work on it exactly as they do on an ecu.zip ECU. Only read requests are generated.
/// </summary>
public static class ModuleEcuFactory
{
    public static EcuFile CreateEcu(ManufacturerProfile profile, ModuleDefinition m)
    {
        var ecu = new EcuFile
        {
            EcuName = m.Name, Protocol = EcuProtocol.Can, Endianness = ByteOrder.Big, FuncAddr = m.Address, FuncName = m.Category,
            SendId = m.Bus.TxHex, RecvId = m.Bus.RxHex, BaudRate = m.Bus.Speed == Comms.CanSpeed.Kbps125 ? 125000 : 500000,
        };
        if (m.IsKwp) { AddKwp(ecu, m); return ecu; }
        foreach (var i in profile.IdentItems)
        {
            var data = new EcuData
            {
                Name = i.Name, BytesCount = i.MaxLength, BitsCount = i.MaxLength * 8, BytesAscii = i.Format == IdentFormat.Ascii, VariableLength = true, Byte = true,
            };
            Add(ecu, i.Did, RequestName(i.Did, i.Name), 4, [(data, 0)]);
        }
        // values that share a record are read with one request
        foreach (var g in m.LiveValues.GroupBy(v => (v.Service, v.Did)))
            Add(ecu, g.Key.Did, LiveRequestName(m, g.First()), (g.Key.Service == 0x01 ? 2 : 3) + g.Max(v => v.At + v.Bytes), g.Select(v => (new EcuData
            {
                // Core computes (raw * Step + Offset) / DivideBy
                Name = v.Name, Unit = v.Unit, BytesCount = v.Bytes, BitsCount = v.Bytes * 8, Scaled = true, Signed = v.Signed,
                Step = v.Step, Offset = v.Offset * v.DivideBy, DivideBy = v.DivideBy, Format = v.Format,
            }, v.At)), g.Key.Service);
        foreach (var r in SignalRequests(profile, m))
            Add(ecu, r.Did, r.RequestName, 4, r.Items.Select(i => (SignalData(i.Name, i.Signal), 0)));
        ecu.Requests.Add(new EcuRequest { Name = "Tester present", SentBytes = "3E00", ManualSend = true, MinBytes = 2 });
        ecu.Requests.Add(new EcuRequest { Name = "Read fault codes", SentBytes = "1902" + profile.DtcMask.ToString("X2"), ManualSend = true, MinBytes = 3 });
        ecu.Requests.Add(new EcuRequest { Name = "Default session", SentBytes = "1001", ManualSend = true, MinBytes = 2 });
        ecu.Requests.Add(new EcuRequest { Name = "Extended session", SentBytes = "1003", ManualSend = true, MinBytes = 2 });
        ecu.ResolveReferences();
        return ecu;
    }

    private const string KwpIdent = "Identification (1A9B)";
    private static readonly (string Name, int FirstByte, int Length)[] KwpItems =
        [("Spare part number", 3, Kwp.PartLength), ("Software version", 3 + Kwp.PartLength, Kwp.SoftwareLength), ("System name", 3 + Kwp.NameOffset, 32)];

    private static void AddKwp(EcuFile ecu, ModuleDefinition m)
    {
        var ident = new EcuRequest { Name = KwpIdent, SentBytes = "1A9B", MinBytes = 3 };
        foreach (var (name, first, length) in KwpItems)
        {
            bool last = name == KwpItems[^1].Name;
            ecu.Data.Add(new EcuData { Name = name, BytesCount = length, BitsCount = length * 8, BytesAscii = true, Byte = true, VariableLength = last });
            ident.ReceiveItems.Add(new DataItem(name, first));
        }
        ecu.Requests.Add(ident);
        for (int block = 1; block <= MeasuringBlockCount; block++)
        {
            var req = new EcuRequest { Name = BlockRequest(block), SentBytes = $"21{block:X2}", MinBytes = 2 };
            for (int field = 0; field < 4; field++)
            {
                var name = FieldName(m, block, field);
                ecu.Data.Add(new EcuData { Name = name, BytesCount = 3, BitsCount = 24, Byte = true, MeasuringValue = true, Unit = KnownBlock(m, block)?.Unit ?? "" });
                req.ReceiveItems.Add(new DataItem(name, 3 + 3 * field));
            }
            ecu.Requests.Add(req);
        }
        ecu.ResolveReferences();
    }

    /// <summary>Blocks offered on the Screens and Graphs pages; units answer the ones they do not have with an error.</summary>
    private const int MeasuringBlockCount = 125, BlocksPerScreen = 5;
    private static string BlockRequest(int block) => $"Measuring block {block:000}";
    private static (string[] Names, string Unit)? KnownBlock(ModuleDefinition m, int block) => m.MeasuringBlocks.TryGetValue(block, out var b) ? b : null;
    private static string FieldName(ModuleDefinition m, int block, int field) =>
        KnownBlock(m, block) is { } b && field < b.Names.Length ? b.Names[field] : $"Block {block:000} value {field + 1}";

    private static void Add(EcuFile ecu, ushort did, string requestName, int minBytes, IEnumerable<(EcuData Data, int At)> values, byte service = 0x22)
    {
        bool obd = service == 0x01;      // answer 41 pid data instead of 62 did(2) data
        var req = new EcuRequest { Name = requestName, SentBytes = obd ? $"01{did:X2}" : $"22{did:X4}", MinBytes = minBytes };
        foreach (var (data, at) in values)
        {
            ecu.Data.Add(data);
            req.ReceiveItems.Add(new DataItem(data.Name, (obd ? 3 : 4) + at));
        }
        ecu.Requests.Add(req);
    }

    private static string LiveRequestName(ModuleDefinition m, LiveValue v) => v.Service == 0x01 ? $"{v.Name} (01 {v.Did:X2})" : RequestName(v.Did, m.LiveValues.First(x => x.Did == v.Did && x.Service == v.Service).Name);

    private static string RequestName(ushort did, string name) => $"{name} ({did:X4})";

    // ---- values of the chosen vehicle model

    private sealed record SignalRequest(ushort Did, string RequestName, IReadOnlyList<(string Name, ModelSignal Signal)> Items);

    /// <summary>One request per DID. Two values of a car may carry the same name, but an ECU definition needs unique ones.</summary>
    private static List<SignalRequest> SignalRequests(ManufacturerProfile profile, ModuleDefinition m)
    {
        var signals = profile.SignalsFor(m);
        var used = new HashSet<string>(profile.IdentItems.Select(i => i.Name).Concat(m.LiveValues.Select(v => v.Name)), StringComparer.OrdinalIgnoreCase);
        var list = new List<SignalRequest>();
        foreach (var g in signals.GroupBy(s => s.Did))
        {
            var items = new List<(string, ModelSignal)>();
            foreach (var s in g)
            {
                var name = s.Name;
                if (!used.Add(name))
                {
                    name = $"{s.Name} ({s.Did:X4})";
                    for (int n = 2; !used.Add(name); n++) name = $"{s.Name} ({s.Did:X4}, {n})";
                }
                items.Add((name, s));
            }
            list.Add(new SignalRequest(g.Key, RequestName(g.Key, g.First().Name), items));
        }
        return list;
    }

    private static EcuData SignalData(string name, ModelSignal s)
    {
        var data = new EcuData
        {
            Name = name, Unit = s.Unit, BitsCount = s.Signal.Length, BytesCount = (s.Signal.Length + 7) / 8, Signed = s.Signal.Signed, Scaled = true, Signal = s.Signal,
        };
        foreach (var t in s.Texts) data.AddListItem(t.Key, t.Value);
        return data;
    }

    /// <summary>A screen is polled as a whole, so long groups are split.</summary>
    private const int SignalsPerScreen = 24;

    private static void AddSignalScreens(EcuLayout layout, ManufacturerProfile profile, ModuleDefinition m)
    {
        foreach (var g in SignalRequests(profile, m).SelectMany(r => r.Items.Select(i => (r.RequestName, i.Name, i.Signal.Group))).GroupBy(x => x.Group.Length > 0 ? x.Group : "Other"))
        {
            var parts = g.Chunk(SignalsPerScreen).ToArray();
            for (int i = 0; i < parts.Length; i++)
                AddScreen(layout, g.Key, parts.Length == 1 ? g.Key : $"{g.Key} {i + 1}", parts[i].Select(x => (x.RequestName, x.Name)));
        }
    }

    public static EcuLayout CreateLayout(ManufacturerProfile profile, ModuleDefinition m)
    {
        var layout = new EcuLayout();
        if (m.IsKwp)
        {
            AddScreen(layout, "Identification", "Identification", KwpItems.Select(i => (KwpIdent, i.Name)));
            if (m.MeasuringBlocks.Count > 0)
                AddScreen(layout, "Live data", "Live data", m.MeasuringBlocks.SelectMany(b => b.Value.Names.Select(n => (BlockRequest(b.Key), n))));
            for (int first = 1; first <= MeasuringBlockCount; first += BlocksPerScreen)
                AddScreen(layout, "Measuring blocks", $"Measuring blocks {first:000}-{first + BlocksPerScreen - 1:000}",
                    Enumerable.Range(first, BlocksPerScreen).SelectMany(b => Enumerable.Range(0, 4).Select(f => (BlockRequest(b), FieldName(m, b, f)))));
            return layout;
        }
        AddScreen(layout, "Identification", "Identification", profile.IdentItems.Select(i => (RequestName(i.Did, i.Name), i.Name)));
        if (m.LiveValues.Count > 0) AddScreen(layout, "Live data", "Live data", m.LiveValues.Select(v => (LiveRequestName(m, v), v.Name)));
        AddSignalScreens(layout, profile, m);
        return layout;
    }

    private static void AddScreen(EcuLayout layout, string category, string name, IEnumerable<(string Request, string Name)> items)
    {
        const int rowHeight = 30;
        var screen = new Screen { Name = name, Width = 640 };
        int y = 10;
        foreach (var (request, item) in items)
        {
            screen.Displays.Add(new ScreenDisplay { DataName = item, RequestName = request, Width = 300, Bounds = new LayoutRect(10, y, 600, 24) });
            y += rowHeight;
        }
        screen.Height = y + 10;
        var cat = layout.Categories.FirstOrDefault(c => c.Name == category);
        if (cat is null) layout.Categories.Add(cat = new ScreenCategory { Name = category });
        cat.ScreenNames.Add(name);
        layout.Screens.Add(screen);
    }
}
