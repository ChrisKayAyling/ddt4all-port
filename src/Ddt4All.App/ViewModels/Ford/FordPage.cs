using Ddt4All.App.Services;
using Ddt4All.App.Services.Real;
using Ddt4All.Manufacturers;
using Ddt4All.Manufacturers.Ford;

namespace Ddt4All.App.ViewModels.Ford;

/// <summary>Services the Ford pages use.</summary>
public sealed record FordPageServices(FordService Ford, IConnectionService Connection, SessionState State, IDialogService Dialogs, IFilePickerService Files, INotificationService Toasts)
{
    public bool IsConnected => Ford.IsConnected;
    public bool IsExpertMode => State.IsExpertMode;

    /// <summary>Calls back (UI thread) when a command may have become available or not.</summary>
    public void OnAvailabilityChanged(Action action)
    {
        void Post() => Avalonia.Threading.Dispatcher.UIThread.Post(action);
        Connection.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IConnectionService.State)) Post(); };
        State.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SessionState.IsExpertMode)) Post(); };
    }
}

/// <summary>A module in a drop-down list.</summary>
public sealed record FordModuleItem(ModuleDefinition Module)
{
    public uint RequestId => Module.Bus.TxId;
    public string Abbrev => FordModules.Abbrev(Module.Bus.TxId);
    public string Address => Module.Address;
    public string Title => $"{Address}  {Module.Name}";
    public override string ToString() => Title;
}
