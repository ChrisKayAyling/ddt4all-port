using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ddt4All.App.Localization;
using Ddt4All.App.Services;
using Ddt4All.Core.Ecu;

namespace Ddt4All.App.ViewModels;

/// <summary>One request of the open ECU that might reset learned values / adaptations.</summary>
public sealed class ResetCandidate
{
    public ResetCandidate(EcuRequest request, string hex, int score, bool needsInput)
    {
        Request = request; Hex = hex; Score = score; NeedsInput = needsInput;
    }

    public EcuRequest Request { get; }
    public string Name => Request.Name;
    public string Hex { get; }
    /// <summary>Keyword relevance: 3 = name mentions both a reset and an adaptation/learning word, 1-2 = one of them, 0 = neither.</summary>
    public int Score { get; }
    public bool NeedsInput { get; }
    public string Badge => Score >= 3 ? "Adaptation reset" : Score > 0 ? "Possible" : "";
    public bool IsLikely => Score >= 3;
}

/// <summary>
/// Generic "reset engine adaptations / learned values" page. ECU definitions (ecu.zip) usually already contain the
/// request that does it (named e.g. "Reset adaptations", "RAZ apprentissages", "Learning values reset"), so this page
/// finds the write-type requests of the open ECU whose names look like a reset, ranks them, and sends the chosen one
/// (optionally after a session-start request) behind an expert-mode gate and a confirmation.
/// </summary>
public sealed partial class AdaptationsViewModel : PageViewModel
{
    private readonly IEcuSession _ecu;
    private readonly SessionState _state;
    private readonly INotificationService _toasts;
    private readonly IDialogService _dialogs;
    private List<ResetCandidate> _all = new();

    // Words that make a request look like "reset" / "adaptation" (accent-stripped, lower case; English + French as used in ecu.zip).
    private static readonly string[] ResetWords = ["reset", "raz", "reinit", "re-init", "re init", "initialis", "init ", "clear", "efface", "erase", "delete", "remise"];
    private static readonly string[] LearnWords = ["adapt", "learn", "apprentis", "self-learn", "selflearn", "correction", "corrections", "trim", "calibrat", "drift"];
    // Services that only read or manage the session; never a reset: 10 session, 11 ECU reset, 14 clear DTC, 17/18/19 DTC read, 1A/21/22/23 reads, 27 security, 3E tester present.
    private static readonly byte[] NonResetServices = [0x01, 0x10, 0x11, 0x14, 0x17, 0x18, 0x19, 0x1A, 0x21, 0x22, 0x23, 0x27, 0x3E, 0x3C];

    public AdaptationsViewModel(IEcuSession ecu, SessionState state, INotificationService toasts, IDialogService dialogs)
    {
        _ecu = ecu; _state = state; _toasts = toasts; _dialogs = dialogs;
        ecu.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(Reload);
        state.PropertyChanged += (_, _) => { OnPropertyChanged(nameof(IsExpert)); RunCommand.NotifyCanExecuteChanged(); };
        Reload();
    }

    public override PageId Id => PageId.Adaptations;
    public override string Title => Loc.T("Adaptations");
    public override void OnNavigatedTo() => Reload();

    public ObservableCollection<ResetCandidate> Candidates { get; } = new();
    public ObservableCollection<EcuRequest> SessionRequests { get; } = new();
    public ObservableCollection<string> Log { get; } = new();

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RunCommand))] private ResetCandidate? _selected;
    [ObservableProperty] private EcuRequest? _sessionRequest;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _showAll;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(RunCommand))] private bool _isBusy;
    [ObservableProperty] private string _ecuName = "";

    public bool HasEcu => _ecu.Ecu is not null;
    public bool NoEcu => !HasEcu;
    public bool IsExpert => _state.IsExpertMode;
    public bool HasNoCandidates => HasEcu && Candidates.Count == 0;

    partial void OnSearchChanged(string value) => Filter();
    partial void OnShowAllChanged(bool value) => Filter();

    private bool CanRun() => Selected is not null && !IsBusy && _ecu.IsConnected && !Selected.NeedsInput;
    private void Reload()
    {
        _all = new();
        SessionRequests.Clear();
        Candidates.Clear();
        EcuName = _ecu.DisplayName ?? "";
        if (_ecu.Ecu is { } ecu)
        {
            _all = FindCandidates(ecu, SessionRequests);
            SessionRequest = SessionRequests.FirstOrDefault(r => Strip(r.Name).Contains("extend") || Strip(r.Name).Contains("diag"))
                             ?? SessionRequests.FirstOrDefault();
        }
        Filter();
        OnPropertyChanged(nameof(HasEcu)); OnPropertyChanged(nameof(NoEcu));
        RunCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Write-type requests of <paramref name="ecu"/>, best reset guesses first; no-input session starts (service 10) go to <paramref name="sessions"/>.</summary>
    internal static List<ResetCandidate> FindCandidates(EcuFile ecu, ICollection<EcuRequest> sessions)
    {
        var list = new List<ResetCandidate>();
        foreach (var r in ecu.Requests)
        {
            var sent = r.GetSentBytesTemplate();
            if (sent.Length == 0) continue;
            bool hasInputs = r.SendItems.Count > 0;
            if (sent[0] == 0x10 && !hasInputs) { sessions.Add(r); continue; }
            if (Array.IndexOf(NonResetServices, sent[0]) >= 0) continue;
            // UDS routine companions that only poll or abort an already-started routine; the "RoutineStart$..." request is the one that resets.
            var lower = Strip(r.Name);
            if (lower.StartsWith("routinestatus") || lower.StartsWith("routinestop") || lower.StartsWith("routineresult")) continue;
            if (!r.TryBuildRequest(null, out var payload, out _) || payload is null) continue;
            list.Add(new ResetCandidate(r, Convert.ToHexString(payload), Score(r.Name), hasInputs));
        }
        return list.OrderByDescending(c => c.Score).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private void Filter()
    {
        var terms = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Candidates.Clear();
        foreach (var c in _all)
        {
            if (!ShowAll && c.Score == 0 && terms.Length == 0) continue;
            var hay = Strip(c.Name) + " " + c.Hex.ToLowerInvariant();
            if (terms.All(t => hay.Contains(Strip(t), StringComparison.Ordinal))) Candidates.Add(c);
        }
        Selected = Candidates.FirstOrDefault(c => c.IsLikely) ?? Candidates.FirstOrDefault();
        OnPropertyChanged(nameof(HasNoCandidates));
    }

    internal static int Score(string name)
    {
        var n = Strip(name);
        bool reset = ResetWords.Any(n.Contains), learn = LearnWords.Any(n.Contains);
        return reset && learn ? 3 : learn ? 2 : reset ? 1 : 0;
    }

    /// <summary>Lower-case, accent-free, so "Apprentissages réinitialisés" matches "reinit".</summary>
    internal static string Strip(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        var c = Selected;
        if (c is null) return;
        if (!_ecu.IsRequestAllowed(c.Request))
        {
            _toasts.Warning(Loc.T("Expert mode required"), Loc.T("Resetting adaptations writes to the ECU. Turn on Expert mode first."));
            return;
        }
        var msg = $"{Loc.T("Send")} \"{c.Name}\" ({c.Hex}) {Loc.T("to")} {EcuName}?\n\n"
                + Loc.T("Ignition on, engine OFF, battery healthy. The ECU will forget its learned values (idle, injector/fuel trims, lambda, EGR/turbo, DPF counters depending on the ECU) and the engine may idle roughly until it has relearned during a drive cycle.");
        if (!await _dialogs.ConfirmAsync(Loc.T("Reset adaptations"), msg, Loc.T("Reset adaptations"), danger: true)) return;

        IsBusy = true;
        Log.Clear();
        try
        {
            var transport = await _ecu.EnsureAddressedAsync();
            if (SessionRequest is { } s)
            {
                var sr = await s.SendAsync(transport);
                Add($"{s.Name}: {Describe(sr)}");
                if (sr.IsNegative) { _toasts.Error(Loc.T("Session start refused"), sr.NegativeResponseText); return; }
            }
            var r = await c.Request.SendAsync(transport);
            // Some ECUs answer 7F xx 78 (response pending) first and the final reply after; the transport layer normally handles that.
            Add($"{c.Name}: {Describe(r)}");
            if (r.IsPositive) _toasts.Success(Loc.T("Adaptations reset"), Loc.T("Cycle the ignition, then let the engine relearn (idle, then a short drive)."));
            else _toasts.Error(Loc.T("Reset failed"), r.NegativeResponseText ?? Loc.T("No/unexpected reply"));
        }
        catch (Exception ex) { Add("ERROR: " + ex.Message); _toasts.Error(Loc.T("Reset adaptations"), ex.Message); }
        finally { IsBusy = false; }
    }

    private void Add(string s) => Log.Add($"{DateTime.Now:HH:mm:ss}  {s}");

    private static string Describe(EcuResponse r) =>
        r.IsNegative ? $"NEGATIVE {Convert.ToHexString(r.Raw)} ({r.NegativeResponseText})"
        : r.IsPositive ? $"OK {Convert.ToHexString(r.Raw)}" : "no reply";
}
