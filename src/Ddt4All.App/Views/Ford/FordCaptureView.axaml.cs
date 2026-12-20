using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Ddt4All.App.ViewModels.Ford;

namespace Ddt4All.App.Views.Ford;

public partial class FordCaptureView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(700) };

    public FordCaptureView()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => { if (DataContext is FordCaptureViewModel { IsRunning: true } vm) vm.RefreshIfChanged(); };
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => _timer.Stop();
        KeyDown += (_, e) => { if (e.Key == Key.Enter && DataContext is FordCaptureViewModel vm && vm.MarkerText.Length > 0) { vm.AddMarkerCommand.Execute(null); e.Handled = true; } };
    }
}
