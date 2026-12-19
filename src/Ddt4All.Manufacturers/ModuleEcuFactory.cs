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
        if (m.IsKwp) { AddKwp(ecu); return ecu; }
        foreach (var i in profile.IdentItems)
            Add(ecu, i.Did, i.Name, new EcuData
            {
                Name = i.Name, BytesCount = i.MaxLength, BitsCount = i.MaxLength * 8, BytesAscii = i.Format == IdentFormat.Ascii, VariableLength = true, Byte = true,
            });
        foreach (var v in m.LiveValues)
            Add(ecu, v.Did, v.Name, new EcuData
            {
                // Core computes (raw * Step + Offset) / DivideBy
                Name = v.Name, Unit = v.Unit, BytesCount = v.Bytes, BitsCount = v.Bytes * 8, Scaled = true,
                Step = v.Step, Offset = v.Offset * v.DivideBy, DivideBy = v.DivideBy, Format = v.Format,
            });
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

    private static void AddKwp(EcuFile ecu)
    {
        var ident = new EcuRequest { Name = KwpIdent, SentBytes = "1A9B", MinBytes = 3 };
        foreach (var (name, first, length) in KwpItems)
        {
            bool last = name == KwpItems[^1].Name;
            ecu.Data.Add(new EcuData { Name = name, BytesCount = length, BitsCount = length * 8, BytesAscii = true, Byte = true, VariableLength = last });
            ident.ReceiveItems.Add(new DataItem(name, first));
        }
        ecu.Requests.Add(ident);
        for (int block = 1; block <= 20; block++)
            ecu.Requests.Add(new EcuRequest { Name = $"Measuring block {block:000}", SentBytes = $"21{block:X2}", ManualSend = true, MinBytes = 2 });
        ecu.ResolveReferences();
    }

    private static void Add(EcuFile ecu, ushort did, string name, EcuData data)
    {
        ecu.Data.Add(data);
        var req = new EcuRequest { Name = RequestName(did, name), SentBytes = $"22{did:X4}", MinBytes = data.VariableLength ? 4 : 3 + data.BytesCount };
        req.ReceiveItems.Add(new DataItem(name, 4));
        ecu.Requests.Add(req);
    }

    private static string RequestName(ushort did, string name) => $"{name} ({did:X4})";

    public static EcuLayout CreateLayout(ManufacturerProfile profile, ModuleDefinition m)
    {
        var layout = new EcuLayout();
        if (m.IsKwp)
        {
            AddScreen(layout, "Identification", "Identification", KwpItems.Select(i => (KwpIdent, i.Name)));
            return layout;
        }
        AddScreen(layout, "Identification", "Identification", profile.IdentItems.Select(i => (RequestName(i.Did, i.Name), i.Name)));
        if (m.LiveValues.Count > 0) AddScreen(layout, "Live data", "Live data", m.LiveValues.Select(v => (RequestName(v.Did, v.Name), v.Name)));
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
        var cat = new ScreenCategory { Name = category };
        cat.ScreenNames.Add(name);
        layout.Categories.Add(cat);
        layout.Screens.Add(screen);
    }
}
