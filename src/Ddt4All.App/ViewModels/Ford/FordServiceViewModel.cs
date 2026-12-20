using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ddt4All.App.Localization;
using Ddt4All.App.Services;
using Ddt4All.Comms;
using Ddt4All.Manufacturers.Ford;
using Ddt4All.Manufacturers.Ford.Service;

namespace Ddt4All.App.ViewModels.Ford;

/// <summary>Guided service functions and output tests.</summary>
public sealed partial class FordServiceViewModel : PageViewModel
{
    private readonly FordPageServices _s;
    private IReadOnlyList<Procedure>? _library;
    private CancellationTokenSource? _cts;

    public FordServiceViewModel(FordPageServices services)
    {
        _s = services;
        services.OnAvailabilityChanged(NotifyCommands);
        services.Ford.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(services.Ford.Modules)) RefreshTargets(); };
        RefreshTargets();
    }

    public override PageId Id => PageId.FordService;
    public override string Title => Loc.T("Service");
    private IReadOnlyList<Procedure> Library => _library ??= _s.Ford.LoadProcedures();

    /// <summary>Reads the procedure files again, so one saved on the Capture page is there.</summary>
    public override void OnNavigatedTo() { if (IsRunning) return; _library = null; BuildList(); }

    private void RefreshTargets()
    {
        var keep = SelectedTarget;
        Targets = _s.Ford.Modules.Select(m => new FordModuleItem(m)).ToArray();
        SelectedTarget = Targets.FirstOrDefault(m => m == keep) ?? Targets.FirstOrDefault();
        OnPropertyChanged(nameof(TargetText)); NotifyCommands();
    }
    public ObservableCollection<Procedure> Items { get; } = new();
    [ObservableProperty] private IReadOnlyList<FordModuleItem> _targets = [];
    public ObservableCollection<string> Output { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowTests))] private bool _showServices = true;
    [ObservableProperty] private Procedure? _selected;
    [ObservableProperty] private FordModuleItem? _selectedTarget;
    [ObservableProperty] private string _result = "";
    [ObservableProperty] private bool _resultOk;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle))] private bool _isRunning;

    public bool ShowTests => !ShowServices;
    public bool IsIdle => !IsRunning;
    public bool HasSelected => Selected is not null;
    public bool NeedsTarget => Selected is { Module: null };
    public bool ExpertRequired => !_s.IsExpertMode;
    public bool HasConditions => Selected?.Conditions.Count > 0;
    public bool HasWarnings => Selected?.Warnings.Count > 0;
    public bool HasManual => Selected?.Manual.Count > 0;
    public string Badge => Selected?.Confidence switch { "standard" => "Standard (ISO 14229 / SAE J1979)", "user" => "Your definition", "captured" => "Captured from a real run, verify before use", _ => "Community-reported, not verified" };
    public string SourceText => Selected?.Source ?? "";
    public string TargetText => Selected is null ? "" : TargetModule()?.Abbrev is { } a ? Loc.F("Runs on {0}", TargetModule()!.Title) : "Choose the module";
    public IEnumerable<string> StepLines => Selected is null ? Enumerable.Empty<string>()
        : Selected.Steps.Select((st, i) => $"{i + 1}.  {st.Hex,-14} {st.Description}" + (st.HoldSeconds > 0 ? $"  (hold {st.HoldSeconds:0.#} s)" : ""))
            .Concat(Selected.Cleanup.Select(st => $"always  {st.Hex,-12} {st.Description}"));

    partial void OnShowServicesChanged(bool value) => BuildList();
    partial void OnSelectedChanged(Procedure? value)
    {
        Output.Clear(); Result = "";
        foreach (var n in new[] { nameof(HasSelected), nameof(NeedsTarget), nameof(HasConditions), nameof(HasWarnings), nameof(HasManual), nameof(Badge), nameof(SourceText), nameof(TargetText), nameof(StepLines) })
            OnPropertyChanged(n);
        NotifyCommands();
    }
    partial void OnSelectedTargetChanged(FordModuleItem? value) { OnPropertyChanged(nameof(TargetText)); NotifyCommands(); }
    partial void OnIsRunningChanged(bool value) => NotifyCommands();

    [RelayCommand] private void ShowServicesTab() => ShowServices = true;
    [RelayCommand] private void ShowTestsTab() => ShowServices = false;

    private void BuildList()
    {
        var keep = Selected?.Id;
        Items.Clear();
        foreach (var p in Library.Where(p => (p.Kind == ProcedureKind.Service) == ShowServices)
                                  .OrderBy(p => p.Category).ThenBy(p => p.Name))
            Items.Add(p);
        Selected = Items.FirstOrDefault(p => p.Id == keep) ?? Items.FirstOrDefault();
    }

    /// <summary>The module of the procedure where the scan found it, else on the bus it usually has.</summary>
    private FordModuleItem? TargetModule() => Selected?.Module is uint id
        ? Targets.FirstOrDefault(t => t.RequestId == id) ?? (FordModules.Find(id.ToString("X3")) is { } m ? new FordModuleItem(m) : null)
        : SelectedTarget;

    private void NotifyCommands() { PreviewCommand.NotifyCanExecuteChanged(); RunCommand.NotifyCanExecuteChanged(); OnPropertyChanged(nameof(ExpertRequired)); }

    private bool CanPreview() => _s.IsConnected && Selected is not null && TargetModule() is not null && !IsRunning;
    private bool CanRun() => CanPreview() && _s.IsExpertMode;

    [RelayCommand(CanExecute = nameof(CanPreview))]
    private async Task PreviewAsync() => await ExecuteAsync(commit: false);

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (!_s.IsExpertMode) return;
        var p = Selected!;
        var lines = string.Join("\n", p.Warnings.Select(w => "• " + w).Concat(p.Conditions.Select(c => "☐ " + c)));
        if (!await _s.Dialogs.ConfirmAsync($"{(p.Kind == ProcedureKind.OutputTest ? "Run test" : "Run")} \"{p.Name}\"?",
                $"This sends commands to {TargetModule()?.Abbrev}. Make sure the conditions below are met.\n\n{lines}", p.Kind == ProcedureKind.OutputTest ? "Start test" : "Run", danger: true))
            return;
        await ExecuteAsync(commit: true);
    }

    [RelayCommand]
    private void Stop() => _cts?.Cancel();

    private async Task ExecuteAsync(bool commit)
    {
        var p = Selected!; var target = TargetModule()!;
        Output.Clear(); Result = ""; IsRunning = true; _cts = new CancellationTokenSource();
        var token = _cts.Token;
        try
        {
            var progress = new Progress<string>(m => Output.Add("→ " + m));
            var res = await _s.Ford.RunAsync(target.Module, s => ProcedureRunner.RunAsync(s, p,
                new ProcedureOptions { Commit = commit, ReadVoltage = _s.Ford.ReadVoltageAsync, Progress = progress }, token));
            foreach (var st in res.Steps) Output.Add($"{(st.Ok ? "✓" : "✗")} {st.Hex,-14} {(string.IsNullOrEmpty(st.Response) ? "" : "→ " + st.Response)}");
            ResultOk = res.Success; Result = res.Message;
            if (commit) { if (res.Success) _s.Toasts.Success(p.Name, res.Message); else _s.Toasts.Error(p.Name, res.Message); }
        }
        catch (Exception ex) when (ex is CommsException or InvalidOperationException or NotSupportedException) { ResultOk = false; Result = ex.Message; _s.Toasts.Error(p.Name, ex.Message); }
        finally { IsRunning = false; _cts = null; }
    }
}
