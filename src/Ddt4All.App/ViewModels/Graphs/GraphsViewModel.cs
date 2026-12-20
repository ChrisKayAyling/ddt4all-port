using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ddt4All.App.Localization;
using Ddt4All.App.Services;
using Ddt4All.App.ViewModels.Screens;
using Ddt4All.App.Views.Graphs;
using Ddt4All.Core.Ecu;
using Ddt4All.Core.Layout;

namespace Ddt4All.App.ViewModels.Graphs;

/// <summary>A numeric live parameter of the open ECU that can be plotted.</summary>
public sealed partial class GraphParam : ObservableObject
{
    public GraphParam(EcuRequest request, DataItem item, EcuData data)
    {
        Request = request; Item = item; Data = data;
    }
    public EcuRequest Request { get; }
    public DataItem Item { get; }
    public EcuData Data { get; }
    public string Name => Item.Name;
    public string RequestName => Request.Name;
    public string Unit => Data.Unit;
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private string _current = "";
    [ObservableProperty] private string _range = "";
    [ObservableProperty] private IBrush _swatch = Brushes.Transparent;
}

/// <summary>
/// Live graphs for any numeric parameter of the open ECU (lambda, injection time, rail pressure, boost...).
/// Reuses <see cref="ScreenLiveEngine"/> (background polling, history, CSV recording) by feeding it a synthetic
/// <see cref="Screen"/> made of the ticked parameters; the chart repaints from a 30 Hz UI timer.
/// </summary>
public sealed partial class GraphsViewModel : PageViewModel
{
    public const int MaxTraces = 8;
    private static readonly Color[] Palette =
    [
        Color.Parse("#4C9AFF"), Color.Parse("#FF8A3D"), Color.Parse("#3DD68C"), Color.Parse("#E5484D"),
        Color.Parse("#B07CFF"), Color.Parse("#F2C94C"), Color.Parse("#2BC4D4"), Color.Parse("#FF6FB5"),
    ];

    private readonly IScreenSession _session;
    private readonly INotificationService _toasts;
    private readonly IFilePickerService? _files;
    private readonly DispatcherTimer _timer;
    private List<GraphParam> _all = new();
    private ScreenLiveEngine? _engine;
    private List<GraphParam> _plotted = new();
    private readonly Stopwatch _clock = new();
    private double[]? _buf;
    private bool _suppress;

    public GraphsViewModel(IScreenSession session, INotificationService toasts, IFilePickerService? files = null)
    {
        _session = session; _toasts = toasts; _files = files;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, (_, _) => Tick());
        session.Changed += () => Dispatcher.UIThread.Post(Reload);
        Reload();
    }

    public override PageId Id => PageId.Graphs;
    public override string Title => Loc.T("Graphs");
    public override void OnNavigatedTo() { if (_all.Count == 0) Reload(); }

    public ObservableCollection<GraphParam> Parameters { get; } = new();
    public IReadOnlyList<int> Windows { get; } = [10, 30, 60, 120, 180];
    /// <summary>Quick filters for the usual suspects.</summary>
    public IReadOnlyList<string> Presets { get; } = ["lambda", "inject", "rail", "boost", "trim", "correct", "temp", "speed", "wheel", "rpm", "pressure"];

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _lanes = true;
    [ObservableProperty] private int _windowSeconds = 30;
    [ObservableProperty] private double _rateHz = 10;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _ecuName = "";
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(PauseCommand))] private LiveState _state = LiveState.Stopped;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartCommand))] private int _checkedCount;
    [ObservableProperty] private bool _isRecording;

    public bool HasEcu => _session.Ecu is not null;
    public bool NoEcu => !HasEcu;
    public MultiTraceChart? Chart { get; set; }

    partial void OnSearchChanged(string value) => ApplyFilter();
    partial void OnRateHzChanged(double value) { if (_engine is { } e) e.RateHz = value; }

    private void Reload()
    {
        _ = StopAsync();
        foreach (var p in _all) p.PropertyChanged -= OnParamChanged;
        _all = new();
        EcuName = _session.Ecu?.EcuName ?? "";
        if (_session.Ecu is { } ecu)
        {
            foreach (var r in ecu.Requests)
            {
                var sent = r.GetSentBytesTemplate();
                // Live-data reads only: OBD 01, KWP 21, UDS 22, no inputs.
                if (sent.Length == 0 || sent[0] is not (0x01 or 0x21 or 0x22) || r.SendItems.Count > 0) continue;
                foreach (var item in r.ReceiveItems)
                {
                    var data = item.Data ?? ecu.GetData(item.Name);
                    if (data is null || data.BytesAscii || data.VariableLength || data.HasList) continue;
                    var p = new GraphParam(r, item, data);
                    p.PropertyChanged += OnParamChanged;
                    _all.Add(p);
                }
            }
            _all = _all.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        ApplyFilter();
        CheckedCount = 0;
        Chart?.SetSeries(Array.Empty<ChartSeries>());
        OnPropertyChanged(nameof(HasEcu)); OnPropertyChanged(nameof(NoEcu));
        Status = _all.Count == 0 && HasEcu ? Loc.T("This ECU has no numeric live-data requests.") : "";
    }

    private void ApplyFilter()
    {
        var terms = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _suppress = true;
        Parameters.Clear();
        foreach (var p in _all)
        {
            // Ticked parameters stay visible whatever the filter says.
            if (p.IsChecked || terms.All(t => p.Name.Contains(t, StringComparison.CurrentCultureIgnoreCase) || p.RequestName.Contains(t, StringComparison.CurrentCultureIgnoreCase)))
                Parameters.Add(p);
        }
        _suppress = false;
    }

    private void OnParamChanged(object? s, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GraphParam.IsChecked) || _suppress) return;
        var p = (GraphParam)s!;
        if (p.IsChecked && _all.Count(x => x.IsChecked) > MaxTraces)
        {
            p.IsChecked = false;
            _toasts.Warning(Loc.T("Too many traces"), $"{Loc.T("At most")} {MaxTraces}.");
            return;
        }
        CheckedCount = _all.Count(x => x.IsChecked);
        _ = RebuildAsync();
    }

    /// <summary>Tick set changed: restart the engine with the new parameter set (keeps running state).</summary>
    private async Task RebuildAsync()
    {
        bool wasRunning = State == LiveState.Running;
        await StopAsync();
        _plotted = _all.Where(p => p.IsChecked).ToList();
        for (int i = 0; i < _plotted.Count; i++)
        {
            var c = Palette[i % Palette.Length];
            _plotted[i].Swatch = new SolidColorBrush(c);
        }
        foreach (var p in _all.Where(p => !p.IsChecked)) { p.Swatch = Brushes.Transparent; p.Current = ""; p.Range = ""; }
        if (_plotted.Count == 0) { Chart?.SetSeries(Array.Empty<ChartSeries>()); return; }
        if (wasRunning) await StartAsync();
        else Status = Loc.T("Press Start to begin plotting.");
    }

    private bool CanStart() => State != LiveState.Running && CheckedCount > 0 && HasEcu;
    private bool CanStop() => State != LiveState.Stopped;
    private bool CanPause() => State == LiveState.Running;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (State == LiveState.Paused && _engine is not null) { _engine.Resume(); State = LiveState.Running; return; }
        var ecu = _session.Ecu;
        if (ecu is null || _plotted.Count == 0) return;
        var transport = await _session.PrepareTransportAsync();
        if (transport is null) { _toasts.Warning(Loc.T("Not connected"), Loc.T("Connect an adapter and open the ECU first.")); return; }

        var screen = new Screen { Name = "Graphs" };
        foreach (var p in _plotted) screen.Displays.Add(new ScreenDisplay { DataName = p.Item.Name, RequestName = p.Request.Name });
        var engine = new ScreenLiveEngine(ecu, screen, transport) { RateHz = RateHz };
        _engine = engine; _buf = null;
        _clock.Restart();
        engine.Start();
        State = LiveState.Running;
        _timer.Start();
        Status = $"{Loc.T("Polling")} {engine.RequestCount} {Loc.T("request(s)")}";
    }

    [RelayCommand(CanExecute = nameof(CanPause))]
    private void Pause() { _engine?.Pause(); State = LiveState.Paused; }

    [RelayCommand(CanExecute = nameof(CanStop))]
    private async Task StopAsync()
    {
        _timer.Stop();
        var e = _engine; _engine = null;
        if (e is not null) { await e.StopAsync(); e.Dispose(); }
        State = LiveState.Stopped;
    }

    [RelayCommand]
    private void SetSearch(string? text) => Search = text ?? "";

    [RelayCommand]
    private void ToggleRecording()
    {
        if (_engine is null) { _toasts.Info(Loc.T("Start plotting first")); return; }
        if (IsRecording) { _engine.StopRecording(); IsRecording = false; _toasts.Info(Loc.T("Recording stopped"), $"{_engine.RecordedRows} {Loc.T("rows")}"); }
        else { _engine.StartRecording(); IsRecording = true; }
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (_engine is null || _engine.RecordedRows == 0) { _toasts.Info(Loc.T("Nothing recorded"), Loc.T("Press Record while plotting, then export.")); return; }
        string? dir = _files is null ? null : await _files.PickFolderAsync(Loc.T("Export recording"));
        if (string.IsNullOrEmpty(dir)) return;
        var path = Path.Combine(dir, $"graph-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        try
        {
            using var w = new StreamWriter(path);
            int n = _engine.ExportCsv(w);
            _toasts.Success(Loc.T("Exported"), $"{n} {Loc.T("rows")} → {path}");
        }
        catch (Exception ex) { _toasts.Error(Loc.T("Export failed"), ex.Message); }
    }

    private void Tick()
    {
        var e = _engine;
        if (e is null || Chart is null) return;
        int want = (int)Math.Clamp(WindowSeconds * Math.Max(1, ObservedHz(e)), 10, ScreenLiveEngine.HistoryLength);
        var series = new List<ChartSeries>(_plotted.Count);
        _buf = _buf is { } b && b.Length >= want ? b : new double[ScreenLiveEngine.HistoryLength];
        for (int i = 0; i < _plotted.Count; i++)
        {
            int n = e.CopyRecent(i, _buf.AsSpan(0, want));
            var vals = new double[n];
            Array.Copy(_buf, vals, n);
            series.Add(new ChartSeries { Name = _plotted[i].Name, Unit = _plotted[i].Unit, Color = ((SolidColorBrush)_plotted[i].Swatch).Color, Values = vals, Count = n });
            var p = _plotted[i];
            p.Current = e.GetText(i) ?? "–";
            var (mn, mx) = e.GetMinMax(i);
            p.Range = double.IsNaN(mn) ? "" : $"{mn:0.###} … {mx:0.###}";
        }
        Chart.SecondsPerSample = 1.0 / Math.Max(0.5, ObservedHz(e));
        Chart.SetSeries(series);
        if (e.LastError is { } err) Status = err;
    }

    /// <summary>Real poll rate (cycles per second since start), used to label the time axis honestly.</summary>
    private double ObservedHz(ScreenLiveEngine e)
    {
        double s = _clock.Elapsed.TotalSeconds;
        return s > 1 && e.CycleCount > 2 ? e.CycleCount / s : RateHz;
    }
}
