using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ddt4All.App.Localization;
using Ddt4All.App.Models;
using Ddt4All.App.Services;
using Ddt4All.App.Services.Real;
using Ddt4All.Comms.Scanning;

namespace Ddt4All.App.ViewModels;

public sealed partial class DtcViewModel : PageViewModel
{
    private readonly IDiagnosticsService _diag;
    private readonly IConnectionService _connection;
    private readonly SessionState _session;
    private readonly INotificationService _toasts;
    private readonly IDialogService _dialogs;
    // makers with a module table (VAG, BMW); null or unused for Renault
    private readonly IManufacturerService? _maker;
    private readonly IModuleDiagnosticsService? _modules;
    private readonly IEcuSession? _ecu;
    private CancellationTokenSource? _cts;
    private string? _readHref;      // module of the list on screen, null = all modules

    public DtcViewModel(IDiagnosticsService diag, IConnectionService connection, SessionState session, INotificationService toasts, IDialogService dialogs,
        IManufacturerService? maker = null, IModuleDiagnosticsService? modules = null, IEcuSession? ecu = null)
    {
        _diag = diag; _connection = connection; _session = session; _toasts = toasts; _dialogs = dialogs;
        _maker = maker; _modules = modules; _ecu = ecu;
        connection.PropertyChanged += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        { OnPropertyChanged(nameof(IsConnected)); ReadCommand.NotifyCanExecuteChanged(); ReadAllCommand.NotifyCanExecuteChanged(); });
        session.PropertyChanged += (_, _) => { OnPropertyChanged(nameof(CanClear)); OnPropertyChanged(nameof(Subtitle)); };
        if (maker is not null) maker.Changed += () => { _cts?.Cancel(); Avalonia.Threading.Dispatcher.UIThread.Post(Reset); };
    }

    public override PageId Id => PageId.Dtcs;
    public override string Title => Loc.T("DTCs");
    public ObservableCollection<DtcItem> Items { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmpty)), NotifyPropertyChangedFor(nameof(ShowHint))] private bool _hasRead;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowHint)), NotifyPropertyChangedFor(nameof(ShowCancel)), NotifyCanExecuteChangedFor(nameof(CancelCommand), nameof(ReadCommand), nameof(ReadAllCommand), nameof(ClearCommand))] private bool _isBusy;
    [ObservableProperty] private bool _includeHistory;
    /// <summary>Progress and result line (module makers only).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasStatus))] private string _statusText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowDetails))] private DtcItem? _selectedItem;
    [ObservableProperty] private string _detailsText = "";

    public bool ShowHint => !HasRead && !IsBusy;
    public bool IsConnected => _connection.State == ConnectionState.Connected;
    public bool IsEmpty => HasRead && Items.Count == 0;
    public bool CanClear => _session.IsExpertMode;
    public string Subtitle => _session.CurrentEcu ?? Loc.T("All ECUs");
    public bool HasModules => _maker is { UsesModules: true } && _modules is not null;
    public bool HasHistoryOption => HasModules && _maker!.Current.HasHistoryOption;
    public bool ShowCancel => HasModules && IsBusy;
    public bool HasStatus => StatusText.Length > 0;
    public bool ShowDetails => HasModules && SelectedItem is not null;

    private bool CanRead => IsConnected && !IsBusy;

    private void Reset()
    {
        Items.Clear(); SelectedItem = null; HasRead = false; StatusText = ""; IncludeHistory = false; _readHref = null;
        foreach (var n in new[] { nameof(HasModules), nameof(HasHistoryOption), nameof(IsEmpty), nameof(Subtitle) }) OnPropertyChanged(n);
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private Task ReadAsync() => HasModules ? ReadModulesAsync(_ecu?.Href) : ReadEcuAsync();

    [RelayCommand(CanExecute = nameof(CanRead))]
    private Task ReadAllAsync() => ReadModulesAsync(null);

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Cancel() => _cts?.Cancel();

    private async Task ReadEcuAsync()
    {
        IsBusy = true;
        try
        {
            var res = await _diag.ReadDtcsAsync(_session.CurrentEcu);
            Items.Clear();
            foreach (var d in res) Items.Add(d);
            HasRead = true;
            OnPropertyChanged(nameof(IsEmpty));
        }
        catch (Exception ex) { _toasts.Error(Loc.T("Read DTC"), ex.Message); }
        finally { IsBusy = false; }
    }

    private async Task ReadModulesAsync(string? href)
    {
        IsBusy = true;
        using var cts = _cts = new CancellationTokenSource();
        try { await LoadModulesAsync(href, cts.Token); }
        catch (OperationCanceledException) { StatusText = Loc.T("Cancelled."); }
        catch (Exception ex) { StatusText = ex.Message; _toasts.Error(Loc.T("Read DTC"), ex.Message); }
        finally { _cts = null; IsBusy = false; }
    }

    private async Task LoadModulesAsync(string? href, CancellationToken ct)
    {
        bool history = IncludeHistory;
        var progress = new Progress<ScanProgress>(p => { if (IsBusy && !ct.IsCancellationRequested && p.Completed < p.Total) StatusText = $"{p.CurrentName} ({p.Completed + 1}/{p.Total})"; });
        var report = await Task.Run(() => _modules!.ReadAsync(href, history, progress, ct), ct);
        ct.ThrowIfCancellationRequested();
        SelectedItem = null;
        Items.Clear();
        foreach (var d in report.Items) Items.Add(d);
        _readHref = href;
        HasRead = true;
        OnPropertyChanged(nameof(IsEmpty));
        StatusText = Loc.F("{0} fault code(s) in {1} module(s) read", report.Items.Count, report.ModulesRead)
            + (report.Problems.Count > 0 ? "  ·  " + Loc.T("not read:") + " " + string.Join("; ", report.Problems) : "");
    }

    [RelayCommand(CanExecute = nameof(CanStartClear))]
    private Task ClearAsync() => HasModules ? ClearModulesAsync() : ClearEcuAsync();
    private bool CanStartClear => !IsBusy;

    private async Task ClearEcuAsync()
    {
        if (!_session.IsExpertMode) { _toasts.Warning(Loc.T("Expert mode required"), Loc.T("Clearing DTCs writes to the ECU.")); return; }
        if (!await _dialogs.ConfirmAsync(Loc.T("Clear DTCs"), Loc.T("Erase all stored fault codes from the selected ECU?"), Loc.T("Clear DTCs"), danger: true)) return;
        IsBusy = true;
        try { await _diag.ClearDtcsAsync(_session.CurrentEcu); Items.Clear(); HasRead = true; OnPropertyChanged(nameof(IsEmpty)); _toasts.Success(Loc.T("DTCs cleared")); }
        catch (Exception ex) { _toasts.Error(Loc.T("Clear DTCs"), ex.Message); }
        finally { IsBusy = false; }
    }

    private static bool CanClearModule(DtcItem i) => !Ddt4All.Manufacturers.ManufacturerRegistry.TryGetModule(i.ModuleHref, out _, out var m) || m.CanClear;

    /// <summary>Clears the modules whose faults are on screen, after naming them in the confirmation, and reads them again: some faults come straight back.</summary>
    private async Task ClearModulesAsync()
    {
        if (!_session.IsExpertMode) { _toasts.Warning(Loc.T("Expert mode required"), Loc.T("Clearing DTCs writes to the ECU.")); return; }
        var targets = Items.Where(i => i.ModuleHref is not null).DistinctBy(i => i.ModuleHref).ToArray();
        var readOnly = targets.Where(t => !CanClearModule(t)).Select(t => t.Module).ToArray();
        targets = targets.Where(CanClearModule).ToArray();
        if (targets.Length == 0 && readOnly.Length > 0) { _toasts.Info(Loc.T("Nothing to clear"), Loc.T("Clearing is switched off for older VW units.")); return; }
        if (targets.Length == 0) { _toasts.Info(Loc.T("Nothing to clear"), Loc.T("Read the fault codes first.")); return; }
        var maker = _maker!.Current;
        var names = string.Join("\n", targets.Select(t => t.Module));
        if (!await _dialogs.ConfirmAsync(Loc.T("Clear DTCs"), Loc.F("Erase all stored fault codes, including their freeze frames, from {0} module(s)?", targets.Length) + "\n\n" + names
                + (readOnly.Length > 0 ? "\n\n" + Loc.T("Not cleared (switched off for older VW units):") + "\n" + string.Join("\n", readOnly) : ""),
                Loc.T("Clear DTCs"), danger: true)) return;
        if (IsBusy || !ReferenceEquals(maker, _maker.Current)) return;
        IsBusy = true;
        using var cts = _cts = new CancellationTokenSource();
        try
        {
            StatusText = Loc.T("Clearing...");
            var hrefs = targets.Select(t => t.ModuleHref!).ToArray();
            var problems = await Task.Run(() => _modules!.ClearAsync(hrefs, cts.Token), cts.Token);
            await LoadModulesAsync(_readHref, cts.Token);
            if (problems.Count > 0) _toasts.Error(Loc.T("Clear DTCs"), string.Join("\n", problems));
            else if (Items.Count(CanClearModule) is > 0 and var back) _toasts.Warning(Loc.T("DTCs cleared"), Loc.F("{0} fault code(s) came back at once.", back));
            else _toasts.Success(Loc.T("DTCs cleared"));
        }
        catch (OperationCanceledException) { StatusText = Loc.T("Cancelled."); }
        catch (Exception ex) { StatusText = ex.Message; _toasts.Error(Loc.T("Clear DTCs"), ex.Message); }
        finally { _cts = null; IsBusy = false; }
    }

    /// <summary>Freeze frame of the selected fault; returns when <see cref="DetailsText"/> is final.</summary>
    internal Task DetailsTask { get; private set; } = Task.CompletedTask;
    partial void OnSelectedItemChanged(DtcItem? value) => DetailsTask = LoadDetailsAsync(value);

    private async Task LoadDetailsAsync(DtcItem? item)
    {
        DetailsText = "";
        if (item is null || !HasModules || IsBusy) return;
        DetailsText = Loc.T("Reading freeze frame...");
        string text;
        try
        {
            var lines = await Task.Run(() => _modules!.ReadFreezeFrameAsync(item));
            text = lines.Count == 0 ? Loc.T("No freeze frame stored.") : string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex) { text = ex.Message; }
        if (ReferenceEquals(SelectedItem, item)) DetailsText = text;
    }
}
