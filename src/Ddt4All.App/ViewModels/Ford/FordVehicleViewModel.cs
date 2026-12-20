using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ddt4All.App.Localization;
using Ddt4All.App.Services;
using Ddt4All.App.Services.Real;
using Ddt4All.Manufacturers.Ford.Live;
using Ddt4All.Manufacturers.Ford.Vehicle;

namespace Ddt4All.App.ViewModels.Ford;

/// <summary>The Ford card of the Connect page: access to MS-CAN, the vehicle model whose values are offered, and what the VIN says.</summary>
public sealed partial class FordVehicleViewModel : ViewModelBase
{
    private static readonly PidSet NoModel = new() { Id = "", Name = "" };
    private readonly FordPageServices _s;
    private readonly Func<string, Task<VehicleDetails>> _lookup;
    private bool _loading;
    private bool _modelsLoaded;

    /// <param name="lookup">Asks the online VIN decoder; replaced in tests.</param>
    public FordVehicleViewModel(FordPageServices services, Func<string, Task<VehicleDetails>>? lookup = null)
    {
        _s = services;
        _lookup = lookup ?? (vin => new NhtsaVinClient().LookupAsync(vin));
        var s = services.Ford.Settings;
        _loading = true;
        _selectedAccess = AccessChoices.FirstOrDefault(c => c.Id == (s.MsCan ?? "")) ?? AccessChoices[0];
        _selectedYear = s.ModelYear is { } y && Years.Contains(y.ToString()) ? y.ToString() : Years[0];
        _includeExperimental = s.IncludeExperimental;
        _loading = false;
        services.Ford.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FordService.IsActive)) { OnPropertyChanged(nameof(IsVisible)); _ = LoadModelsAsync(); }
            if (e.PropertyName == nameof(FordService.Vin)) OnVinChanged();
        };
    }

    public bool IsVisible => _s.Ford.IsActive;

    // ---- MS-CAN

    public IReadOnlyList<ChoiceItem> AccessChoices { get; } =
    [
        new("", "By adapter type"), new("automatic", "Switched by the adapter"), new("manual", "Switch on the adapter"), new("off", "Not available"),
    ];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AccessHint))] private ChoiceItem _selectedAccess;
    public string AccessHint => SelectedAccess.Id switch
    {
        "automatic" => Loc.T("For OBDLink EX and vLinker FS. Do not choose this for an adapter without MS-CAN: it would disturb the main bus."),
        "manual" => Loc.T("For ELM327 adapters with an HS/MS switch. You are asked to move it when needed. Connect with the switch on HS-CAN."),
        "off" => Loc.T("Only the modules on HS-CAN are reached."),
        _ => Loc.T("Automatic with the OBDLink EX profile, otherwise only HS-CAN. With a vLinker FS choose \"Switched by the adapter\"."),
    };
    partial void OnSelectedAccessChanged(ChoiceItem value) { if (value is not null) _s.Ford.SetMsCanAccess(value.Id.Length == 0 ? null : value.Id); }

    // ---- model

    [ObservableProperty] private IReadOnlyList<PidSet> _models = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ModelCredit))] private PidSet? _selectedModel;
    [ObservableProperty] private string _selectedYear;
    [ObservableProperty] private bool _includeExperimental;
    public IReadOnlyList<string> Years { get; } = ["-", .. Enumerable.Range(1996, DateTime.Now.Year + 2 - 1996).Reverse().Select(y => y.ToString())];
    public string ModelCredit => SelectedModel?.Attribution ?? "";

    /// <summary>Reads the model files (about 1 MB) in the background the first time the card is shown.</summary>
    public async Task LoadModelsAsync()
    {
        if (!IsVisible || _modelsLoaded) return;
        _modelsLoaded = true;
        var all = await Task.Run(_s.Ford.LoadModels);
        _loading = true;
        Models = [NoModel, .. all.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)];
        SelectedModel = Models.FirstOrDefault(m => m.Id == _s.Ford.Settings.Model) ?? NoModel;
        _loading = false;
    }

    partial void OnSelectedModelChanged(PidSet? value) => _ = ApplyModelAsync();
    partial void OnSelectedYearChanged(string value) => _ = ApplyModelAsync();
    partial void OnIncludeExperimentalChanged(bool value) => _ = ApplyModelAsync();

    private async Task ApplyModelAsync()
    {
        if (_loading) return;
        try { await _s.Ford.SetModelAsync(_modelsLoaded && Models.Count > 0 ? SelectedModel?.Id : _s.Ford.Settings.Model, int.TryParse(SelectedYear, out var y) ? y : null, IncludeExperimental); }
        catch (Exception ex) { _s.Toasts.Error(Loc.T("Could not open ECU"), ex.Message); }
    }

    private void Select(PidSet? model, int? year)
    {
        _loading = true;
        if (model is not null) SelectedModel = model;
        if (year is { } y && Years.Contains(y.ToString())) SelectedYear = y.ToString();
        _loading = false;
        _ = ApplyModelAsync();
    }

    // ---- VIN

    public string? Vin => _s.Ford.Vin;
    public bool HasVin => Vin is not null;
    [ObservableProperty] private string _vehicleText = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(LookUpCommand))] private bool _isLookingUp;

    private void OnVinChanged()
    {
        OnPropertyChanged(nameof(Vin)); OnPropertyChanged(nameof(HasVin));
        LookUpCommand.NotifyCanExecuteChanged();
        if (Vin is not { } vin) { VehicleText = ""; return; }
        var i = VinDecoder.Decode(vin);
        var parts = new List<string>();
        if (i.Manufacturer is { } m) parts.Add(m);
        if (i.Country is { } c) parts.Add(c);
        if (i.ModelYears.Count > 0) parts.Add(Loc.F("model year {0}", i.CheckDigitApplies ? i.ModelYear : string.Join(" / ", i.ModelYears)));
        if (i.CheckDigitApplies && !i.CheckDigitOk) parts.Add(Loc.T("check digit is wrong"));
        VehicleText = string.Join(" · ", parts);
    }

    private bool CanLookUp() => HasVin && !IsLookingUp;

    /// <summary>Only on request: the VIN leaves the computer.</summary>
    [RelayCommand(CanExecute = nameof(CanLookUp))]
    private async Task LookUpAsync()
    {
        if (Vin is not { } vin) return;
        if (!await _s.Dialogs.ConfirmAsync(Loc.T("Look up the VIN online?"),
                Loc.T("The vehicle identification number is sent to the free decoder of the US road safety authority (vpic.nhtsa.dot.gov). It knows cars sold in North America best."), Loc.T("Send VIN"))) return;
        IsLookingUp = true;
        try
        {
            var d = await _lookup(vin);
            await LoadModelsAsync();
            if (d.Title.Length > 0) VehicleText = d.Title + (d.Engine is { Length: > 0 } e ? " · " + e : "");
            var best = PidCatalog.SetsFor(Models.Where(m => m.Id.Length > 0).ToArray(), d.Model, d.ModelYear).FirstOrDefault();
            if (d.Model is { Length: > 0 } && best is not null)
            {
                Select(best, d.ModelYear);
                _s.Toasts.Success(Loc.F("Vehicle model: {0}", best.Name));
            }
            else _s.Toasts.Warning(Loc.T("The decoder does not know this car"), d.Error ?? Loc.T("Choose the model yourself."));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidDataException or IOException)
        { _s.Toasts.Error(Loc.T("VIN lookup failed"), ex.Message); }
        finally { IsLookingUp = false; }
    }
}
