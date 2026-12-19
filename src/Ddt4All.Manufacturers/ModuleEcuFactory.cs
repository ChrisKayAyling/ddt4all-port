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
            SendId = m.Bus.TxHex, RecvId = m.Bus.RxHex, BaudRate = 500000,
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
        foreach (var g in m.LiveValues.GroupBy(v => v.Did))
            Add(ecu, g.Key, LiveRequestName(m, g.First()), 3 + g.Max(v => v.At + v.Bytes), g.Select(v => (new EcuData
            {
                // Core computes (raw * Step + Offset) / DivideBy
                Name = v.Name, Unit = v.Unit, BytesCount = v.Bytes, BitsCount = v.Bytes * 8, Scaled = true, Signed = v.Signed,
                Step = v.Step, Offset = v.Offset * v.DivideBy, DivideBy = v.DivideBy, Format = v.Format,
            }, v.At)));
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

    private static void Add(EcuFile ecu, ushort did, string requestName, int minBytes, IEnumerable<(EcuData Data, int At)> values)
    {
        var req = new EcuRequest { Name = requestName, SentBytes = $"22{did:X4}", MinBytes = minBytes };
        foreach (var (data, at) in values)
        {
            ecu.Data.Add(data);
            req.ReceiveItems.Add(new DataItem(data.Name, 4 + at));
        }
        ecu.Requests.Add(req);
    }

    private static string LiveRequestName(ModuleDefinition m, LiveValue v) => RequestName(v.Did, m.LiveValues.First(x => x.Did == v.Did).Name);

    private static string RequestName(ushort did, string name) => $"{name} ({did:X4})";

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
