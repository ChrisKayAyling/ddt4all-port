using CommunityToolkit.Mvvm.ComponentModel;
using Ddt4All.App.Localization;
using Ddt4All.App.Models;
using Ddt4All.Comms.Elm;
using Ddt4All.Manufacturers;
using Ddt4All.Manufacturers.Ford;
using Ddt4All.Manufacturers.Ford.Coding;
using Ddt4All.Manufacturers.Ford.Live;
using Ddt4All.Manufacturers.Ford.Service;
using Microsoft.Extensions.Logging;

namespace Ddt4All.App.Services.Real;

/// <summary>What the Ford pages share: the chosen vehicle model, the modules of the car, the user's own files and exclusive access to one module.</summary>
public sealed class FordService : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly IManufacturerService _maker;
    private readonly IConnectionService _connection;
    private readonly IModuleDiagnosticsService _modules;
    private readonly IEcuSession _session;
    private readonly ILogger<FordService>? _log;
    private readonly string _configDir;
    private IReadOnlyList<PidSet>? _models;

    public FordService(ISettingsService settings, IManufacturerService maker, IConnectionService connection, IModuleDiagnosticsService modules, IEcuSession session,
        string? configDir = null, string? dataDir = null, ILogger<FordService>? log = null)
    {
        _settings = settings; _maker = maker; _connection = connection; _modules = modules; _session = session; _log = log;
        _configDir = Path.Combine(configDir ?? AppPaths.ConfigDir, "ford");
        Backups = new BackupStore(Path.Combine(dataDir ?? AppPaths.DataDir, "ford", "backups"));
        Profile = (FordProfile)ManufacturerRegistry.Get(ManufacturerId.Ford);
        ApplySettings();
        modules.FittedChanged += () => Avalonia.Threading.Dispatcher.UIThread.Post(RaiseVehicle);
        maker.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(RaiseVehicle);
    }

    public FordProfile Profile { get; }
    public bool IsActive => ReferenceEquals(_maker.Current, Profile);
    public bool IsConnected => IsActive && _connection.State == ConnectionState.Connected && _connection.AddressableTransport is not null;
    public FordSettings Settings => _settings.Current.Ford;

    // ---- the user's own files

    public string DefinitionsDir => Path.Combine(_configDir, "definitions");
    public string ModelsDir => Path.Combine(_configDir, "pids");
    public string ServiceDir => Path.Combine(_configDir, "service");
    public BackupStore Backups { get; }
    private void Warn(string message) => _log?.LogWarning("Ford file skipped: {Message}", message);

    /// <summary>Read from disk on every call, so a new file appears without a restart.</summary>
    public IReadOnlyList<CodingDefinition> LoadDefinitions() => DefinitionLibrary.Load(DefinitionsDir, Warn);
    public IReadOnlyList<Procedure> LoadProcedures() => ProcedureLibrary.Load(ServiceDir, Warn);
    public IReadOnlyList<PidSet> LoadModels() => _models = PidCatalog.Load(ModelsDir, Warn);

    // ---- vehicle

    /// <summary>Modules to choose from: those of the last scan, or the known ones when nothing was scanned yet.</summary>
    public IReadOnlyList<ModuleDefinition> Modules => IsActive && _modules.Fitted.Count > 0 ? _modules.Fitted : Profile.Modules;
    public bool HasScan => IsActive && _modules.Fitted.Count > 0;
    public string? Vin => IsActive ? _modules.LastVin : null;

    private void RaiseVehicle() { OnPropertyChanged(nameof(IsActive)); OnPropertyChanged(nameof(Modules)); OnPropertyChanged(nameof(HasScan)); OnPropertyChanged(nameof(Vin)); }

    private void ApplySettings()
    {
        var s = Settings;
        PidSet? set = null;
        if (s.Model is { Length: > 0 } id)
        {
            // only the chosen file is parsed at startup
            try { set = (_models ?? (Directory.Exists(ModelsDir) && Directory.EnumerateFiles(ModelsDir, "*.json").Any() ? LoadModels() : null))?.FirstOrDefault(m => m.Id == id) ?? PidCatalog.BuiltInSet(id); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn(ex.Message); }
        }
        Profile.SignalSet = set; Profile.ModelYear = s.ModelYear; Profile.IncludeExperimental = s.IncludeExperimental;
    }

    /// <summary>Changes which model-specific values are offered, and rebuilds the module that is open.</summary>
    public async Task SetModelAsync(string? modelId, int? year, bool includeExperimental)
    {
        _settings.Update(s => { s.Ford.Model = string.IsNullOrEmpty(modelId) ? null : modelId; s.Ford.ModelYear = year; s.Ford.IncludeExperimental = includeExperimental; });
        ApplySettings();
        _maker.NotifyModulesChanged();
        if (IsActive && _session.SourcePath is null && _session.Href is { } href && ManufacturerRegistry.TryGetModule(href, out var p, out _) && ReferenceEquals(p, Profile))
            await _session.OpenAsync(href);
    }

    public void SetMsCanAccess(string? access)
    {
        _settings.Update(s => s.Ford.MsCan = access);
        (_connection as ConnectionService)?.ApplyBusAccess();
    }

    // ---- access

    /// <summary>Runs a job of several requests on one module; nothing else is sent in between.</summary>
    public Task<T> RunAsync<T>(ModuleDefinition module, Func<ModuleSession, Task<T>> job, CancellationToken ct = default)
    {
        if (!IsConnected || _connection.AddressableTransport is not { } t) throw new InvalidOperationException(Loc.T("Not connected"));
        if (t is not ElmTransport) throw new NotSupportedException(Loc.F("{0} needs an ELM327-type CAN adapter, not DoIP.", Profile.Name));
        return Task.Run(() => ModuleSession.RunAsync(t, module, job, patient: true, ct), ct);
    }

    /// <summary>Part numbers, which decide between definitions of several generations.</summary>
    public async Task<IReadOnlyList<string>> ReadPartNumbersAsync(ModuleDefinition module)
    {
        if (_connection.AddressableTransport is not { } t) return [];
        var ident = await Task.Run(() => new ModuleDiagnostics(Profile, t).ReadIdentAsync(module));
        return ident.Where(i => i.Key is 0xF188 or 0xF113 or 0xF124 or 0xF187).Select(i => i.Value).ToArray();
    }

    public async ValueTask<double?> ReadVoltageAsync(CancellationToken ct) =>
        _connection.AddressableTransport is ElmTransport elm ? await elm.ReadVoltageAsync(ct).ConfigureAwait(false) : null;
}
