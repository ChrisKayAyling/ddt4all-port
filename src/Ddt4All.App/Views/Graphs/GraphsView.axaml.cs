using Avalonia.Controls;
using Ddt4All.App.ViewModels.Graphs;

namespace Ddt4All.App.Views.Graphs;

public partial class GraphsView : UserControl
{
    public GraphsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => { if (DataContext is GraphsViewModel vm) vm.Chart = this.FindControl<MultiTraceChart>("Chart"); };
    }
}
