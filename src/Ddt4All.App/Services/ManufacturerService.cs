using Ddt4All.Manufacturers;

namespace Ddt4All.App.Services;

/// <summary>The car maker the app works for. Renault (the default) uses ecu.zip; the others use the module tables of Ddt4All.Manufacturers.</summary>
public interface IManufacturerService
{
    IReadOnlyList<ManufacturerProfile> All { get; }
    ManufacturerProfile Current { get; }
    /// <summary>True when the current maker works with a module table instead of the ecu.zip database.</summary>
    bool UsesModules => !Current.UsesDefinitionDatabase;
    /// <summary>Selects and persists a maker. UI code goes through <c>MainWindowViewModel</c>, which also closes the open ECU.</summary>
    void Set(ManufacturerProfile profile);
    event Action? Changed;
    /// <summary>The module list or the values of the current maker changed (another vehicle model was chosen).</summary>
    event Action? ModulesChanged;
    void NotifyModulesChanged();
}

public sealed class ManufacturerService : IManufacturerService
{
    private readonly ISettingsService _settings;
    private readonly SessionState _state;

    public ManufacturerService(ISettingsService settings, SessionState state)
    {
        _settings = settings; _state = state;
        Current = ManufacturerRegistry.FromSettings(settings.Current.Manufacturer);
        foreach (var p in All)
            if (!p.UsesDefinitionDatabase) p.UserDescriptionsPath = Path.Combine(AppPaths.ConfigDir, $"dtc_descriptions_{p.SettingsId}.json");
        Apply();
    }

    public IReadOnlyList<ManufacturerProfile> All => ManufacturerRegistry.All;
    public ManufacturerProfile Current { get; private set; }
    public event Action? Changed;
    public event Action? ModulesChanged;
    public void NotifyModulesChanged() => ModulesChanged?.Invoke();

    public void Set(ManufacturerProfile profile)
    {
        if (ReferenceEquals(profile, Current)) return;
        Current = profile;
        _settings.Update(s => s.Manufacturer = profile.SettingsId);
        Apply();
        Changed?.Invoke();
    }

    private void Apply()
    {
        _state.ClearNeedsExpertMode = !Current.UsesDefinitionDatabase;
        _state.AllowObdRequests = Current.UsesObdRequests;
    }
}
