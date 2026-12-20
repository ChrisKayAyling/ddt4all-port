using Ddt4All.App.Localization;
using Ddt4All.App.Models;
using Ddt4All.Core.Database;
using Ddt4All.Core.Ecu;
using Ddt4All.Core.Layout;
using Ddt4All.Manufacturers;
using AppEcuEntry = Ddt4All.App.Models.EcuEntry;

namespace Ddt4All.App.Services.Real;

/// <summary>The catalog of the selected maker: ecu.zip (the inner service, untouched) for Renault, the module table for the others.</summary>
public sealed class ManufacturerCatalogService : IEcuCatalogService, IDisposable
{
    private readonly IEcuCatalogService _inner;
    private readonly IManufacturerService _maker;

    public ManufacturerCatalogService(IEcuCatalogService inner, IManufacturerService maker)
    {
        _inner = inner; _maker = maker;
        inner.Changed += () => Changed?.Invoke();
        maker.Changed += () => Changed?.Invoke();
        maker.ModulesChanged += () => Changed?.Invoke();
    }

    public event Action? Changed;
    public string? DatabasePath => _maker.UsesModules ? null : _inner.DatabasePath;
    public bool IsAvailable => _maker.UsesModules || _inner.IsAvailable;
    public string? Error => _maker.UsesModules ? null : _inner.Error;
    public EcuDatabase? Database => _maker.UsesModules ? null : _inner.Database;

    public Task<EcuCatalog> LoadAsync(CancellationToken ct = default) =>
        _maker.UsesModules ? Task.FromResult(Build(_maker.Current)) : _inner.LoadAsync(ct);

    public Task<bool> SetDatabasePathAsync(string path, CancellationToken ct = default) => _inner.SetDatabasePathAsync(path, ct);

    public Task<EcuFile> LoadEcuAsync(string href, CancellationToken ct = default) =>
        ManufacturerRegistry.TryGetModule(href, out var p, out var m) ? Task.FromResult(ModuleEcuFactory.CreateEcu(p, m))
        : _maker.UsesModules ? throw new InvalidOperationException(Loc.F("Unknown module '{0}'.", href))
        : _inner.LoadEcuAsync(href, ct);

    public Task<EcuLayout?> LoadLayoutAsync(string href, CancellationToken ct = default) =>
        ManufacturerRegistry.TryGetModule(href, out var p, out var m) ? Task.FromResult<EcuLayout?>(ModuleEcuFactory.CreateLayout(p, m))
        : _inner.LoadLayoutAsync(href, ct);

    internal static EcuCatalog Build(ManufacturerProfile p)
    {
        var rows = p.Modules.Select(m => new AppEcuEntry
        {
            Id = m.Href, Name = m.Name, Address = m.Address, Protocol = "CAN", Project = "", ProjectName = m.Category,
            VehicleCode = m.Category, Manufacturer = p.Name, Model = m.Category, Group = m.Category,
            File = CanIds(m), SearchKey = $"{m.Name} {m.Address} {m.Category} can {CanIds(m)}".ToLowerInvariant(),
        }).ToArray();
        return new EcuCatalog(rows, [], ["CAN"]);
    }

    /// <summary>"CAN 715 -> 77F", with the address byte for BMW and the bus for Ford.</summary>
    internal static string CanIds(ModuleDefinition m) =>
        m.Bus.Protocol == Ddt4All.Comms.EcuProtocol.VwTp20 ? $"TP2.0 {m.Bus.FuncAddress:X2}" :
        m.Bus.ExtAddress is { } ext ? $"CAN {m.Bus.TxHex} [{ext:X2}] -> {m.Bus.RxHex}" : $"{BusName(m)} {m.Bus.TxHex} -> {m.Bus.RxHex}";

    /// <summary>"CAN", or the name of the bus for makers with two of them.</summary>
    private static string BusName(ModuleDefinition m) =>
        !ManufacturerRegistry.Get(m.Manufacturer).HasMsCan ? "CAN" : m.Bus.Speed == Ddt4All.Comms.CanSpeed.Kbps125 ? "MS-CAN" : "HS-CAN";

    public void Dispose() => (_inner as IDisposable)?.Dispose();
}
