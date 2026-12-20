using CommunityToolkit.Mvvm.ComponentModel;

namespace Ddt4All.App.Services;

/// <summary>Shared, app-wide runtime state (not persisted). Expert mode is deliberately reset on every launch.</summary>
public sealed partial class SessionState : ObservableObject
{
    [ObservableProperty] private bool _isExpertMode;
    [ObservableProperty] private string? _currentEcu;

    /// <summary>Diagnostic service ids that are harmless (read-only) outside expert mode (from the Python reference).</summary>
    private static readonly byte[] SafeServices = [0x10, 0x12, 0x14, 0x17, 0x19, 0x1A, 0x21, 0x22, 0x23, 0x3E];

    /// <summary>
    /// The reference treats service 14 (clear fault memory) as harmless. That stays so for Renault; for the other makers every way to send it,
    /// the terminal included, needs expert mode.
    /// </summary>
    public bool ClearNeedsExpertMode { get; set; }

    /// <summary>Service 01 (current OBD values) only reads; it is allowed for makers whose engine values use it.</summary>
    public bool AllowObdRequests { get; set; }

    public bool IsSafeRequest(byte serviceId) => (Array.IndexOf(SafeServices, serviceId) >= 0 || serviceId == 0x01 && AllowObdRequests) && !(serviceId == 0x14 && ClearNeedsExpertMode);
}
