using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Ddt4All.App.Models;
using Ddt4All.App.Services;
using Ddt4All.App.Services.Real;
using Ddt4All.App.ViewModels;
using Ddt4All.App.ViewModels.Graphs;
using Ddt4All.App.ViewModels.Screens;
using Ddt4All.App.Views;
using Ddt4All.Core.Editing;
using Ddt4All.Manufacturers;
using Microsoft.Extensions.DependencyInjection;

namespace Ddt4All.App.Tests;

/// <summary>VAG and BMW through the real services, pages and the built-in simulators; and Renault left as it was.</summary>
public class ManufacturerTests
{
    internal sealed class RealApp : IDisposable
    {
        private readonly string _home = Path.Combine(Path.GetTempPath(), "ddt4all-maker-" + Guid.NewGuid().ToString("N"));
        public AutoDialogs Dialogs { get; } = new();
        public ServiceProvider Services { get; }
        public MainWindowViewModel Main { get; }
        public MainWindow Window { get; }
        public string SettingsPath => Path.Combine(_home, "settings.json");

        public RealApp(string maker = "renault", string theme = "light", IFilePickerService? files = null)
        {
            Directory.CreateDirectory(_home);
            File.WriteAllText(SettingsPath, $"{{\"language\":\"en\",\"theme\":\"{theme}\",\"manufacturer\":\"{maker}\"}}");
            Services = AppHost.Create(new AppHostOptions { SettingsPath = SettingsPath, FileLogging = false, Dialogs = Dialogs, FilePicker = files });
            var settings = Services.GetRequiredService<ISettingsService>();
            Services.GetRequiredService<IThemeService>().Apply(theme, "blue");
            Main = Services.GetRequiredService<MainWindowViewModel>();
            Window = new MainWindow(settings) { DataContext = Main, Width = 1280, Height = 780 };
            Window.Show();
            TestApp.Pump();
        }

        public T Get<T>() where T : notnull => Services.GetRequiredService<T>();
        public T Page<T>(PageId id) where T : PageViewModel { Main.NavigateTo(id); TestApp.Pump(); return (T)Main.CurrentPage!; }
        public async Task PumpAsync(int ms = 150) { var end = DateTime.UtcNow.AddMilliseconds(ms); while (DateTime.UtcNow < end) { await Task.Delay(15); TestApp.Pump(); } }

        public async Task WaitAsync(Func<bool> done, int seconds = 20)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (!done()) { Assert.True(DateTime.UtcNow < end, "timed out"); await Task.Delay(15); TestApp.Pump(); }
        }

        public async Task ConnectAsync()
        {
            await Get<IConnectionService>().ConnectAsync(new ConnectionRequest(TransportKind.Serial, null, 38400, null, 0, DeviceProfile.All[0], true, false));
            await PumpAsync(50);
        }

        public void Screenshot(string name)
        {
            TestApp.Pump(); TestApp.Pump();
            using var f = File.Create(Path.Combine(TestApp.FindScreenshotDir(), name + ".png"));
            Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(Window)!.Save(f, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        public void Dispose()
        {
            Window.Close();
            Services.Dispose();
            try { Directory.Delete(_home, true); } catch { }
        }
    }

    private static ManufacturerProfile Vag => ManufacturerRegistry.Get(ManufacturerId.Vag);
    private static ManufacturerProfile Bmw => ManufacturerRegistry.Get(ManufacturerId.Bmw);

    [AvaloniaFact]
    public void Renault_stays_the_default_and_is_unchanged()
    {
        using var app = new RealApp();
        Assert.Equal(ManufacturerId.Renault, app.Main.SelectedManufacturer.Id);
        Assert.All(app.Main.MainItems, i => Assert.True(i.IsVisible));
        Assert.True(app.Get<SessionState>().IsSafeRequest(0x14));           // as in the Python reference
        var scan = app.Page<DashboardViewModel>(PageId.Dashboard).Scan!;
        Assert.True(scan.HasDatabase);
        Assert.Equal("Vehicle project", scan.FilterLabel);
        var dtc = app.Page<DtcViewModel>(PageId.Dtcs);
        Assert.False(dtc.HasModules);
        Assert.False(dtc.HasHistoryOption);
        // settings of older versions have no manufacturer entry
        Assert.Equal("renault", new AppSettings().Manufacturer);
    }

    [AvaloniaFact]
    public async Task Switching_is_persisted_and_adapts_the_pages()
    {
        using var app = new RealApp();
        app.Page<Ddt4All.App.ViewModels.Plugins.PluginsViewModel>(PageId.Plugins);
        await app.Main.SwitchManufacturerAsync(Vag);
        app.Get<ISettingsService>().SaveNow();
        Assert.Contains("\"manufacturer\": \"vag\"", File.ReadAllText(app.SettingsPath));
        Assert.False(app.Main.MainItems.Single(i => i.Id == PageId.Plugins).IsVisible);
        Assert.Equal(PageId.Dashboard, app.Main.CurrentPage!.Id);
        Assert.False(app.Get<SessionState>().IsSafeRequest(0x14));

        var browser = app.Page<EcuBrowserViewModel>(PageId.EcuBrowser);
        await app.WaitAsync(() => browser.Rows.Count > 0);
        Assert.False(browser.DatabaseMissing);
        Assert.Contains(browser.Rows.OfType<EcuEntry>(), e => e.Address == "15" && e.File == "CAN 715 -> 77F");

        await app.Main.SwitchManufacturerAsync(Bmw);
        await app.WaitAsync(() => browser.Rows.OfType<EcuEntry>().Any(e => e.Name.StartsWith("DME")));
        await app.Main.SwitchManufacturerAsync(ManufacturerRegistry.Default);
        await app.WaitAsync(() => browser.Rows.Count == 0);                 // no ecu.zip here: the original empty state
        Assert.True(browser.DatabaseMissing);
        Assert.True(app.Main.MainItems.Single(i => i.Id == PageId.Plugins).IsVisible);
        Assert.True(app.Get<SessionState>().IsSafeRequest(0x14));
    }

    [AvaloniaFact]
    public async Task Vag_scan_open_screens_and_graphs()
    {
        using var app = new RealApp("vag");
        await app.ConnectAsync();
        var scan = app.Page<DashboardViewModel>(PageId.Dashboard).Scan!;
        Assert.Equal("Modules", scan.FilterLabel);
        await scan.StartScanCommand.ExecuteAsync(null);
        await app.PumpAsync();
        Assert.Equal(12, scan.Results.Count);
        Assert.Contains("VIN WVWZZZSIM00000001", scan.StatusText);
        Assert.Contains("04E 000 000 A", scan.Results[0].Ident);

        await scan.Results[0].OpenCommand.ExecuteAsync(null);
        await app.PumpAsync();
        Assert.Equal(PageId.Screens, app.Main.CurrentPage!.Id);
        Assert.Equal("Engine electronics (01)", app.Get<SessionState>().CurrentEcu);

        var session = app.Get<IEcuSession>();
        var t = await session.EnsureAddressedAsync();
        Assert.Same(t, session.Transport);
        Assert.Equal(0x62, (await t.RequestAsync(new byte[] { 0x22, 0xF4, 0x0C }))[0]);

        var graphs = app.Page<GraphsViewModel>(PageId.Graphs);
        Assert.Contains(graphs.Parameters, p => p.Name == "Engine speed");
        Assert.DoesNotContain(graphs.Parameters, p => p.Name == "Coding");  // identification is not plottable

        // terminal requests follow the open module even after other modules were polled
        await app.Get<IModuleDiagnosticsService>().ReadAsync(null, false);
        Assert.Contains("30 34 45", await app.Get<IConnectionService>().SendRawAsync("22 F1 87"));
        session.Close();
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Get<IConnectionService>().SendRawAsync("22 F1 87"));
    }

    [AvaloniaFact]
    public async Task Edited_module_definition_keeps_the_module_address()
    {
        using var app = new RealApp("bmw");
        await app.ConnectAsync();
        var session = app.Get<IEcuSession>();
        await session.OpenAsync("bmw:12");
        session.SetLoaded(session.Ecu!.Clone(), session.Layout, null);      // what the data editor does
        Assert.Equal((byte)0xF1, session.Address!.RxExtAddress);
        Assert.Equal((byte)0x12, session.Address.ExtAddress);
        Assert.True(session.Ecu!.GetData("VIN")!.VariableLength);
    }

    [AvaloniaFact]
    public async Task Dtc_page_reads_all_modules_shows_freeze_frames_and_clears_only_in_expert_mode()
    {
        using var app = new RealApp("vag");
        await app.ConnectAsync();
        var dtc = app.Page<DtcViewModel>(PageId.Dtcs);
        await dtc.ReadAllCommand.ExecuteAsync(null);
        Assert.Equal(7, dtc.Items.Count);
        Assert.Contains(dtc.Items, i => i.Code == "P0299-00" && i.Module == "01 Engine electronics" && i.IsActive && i.Description.StartsWith("Turbocharger"));

        dtc.SelectedItem = dtc.Items.First(i => i.Code == "P0299-00");
        await dtc.DetailsTask;
        Assert.Contains("Engine speed: 2400 rpm", dtc.DetailsText);

        await dtc.ClearCommand.ExecuteAsync(null);                          // safe mode: nothing happens
        Assert.Equal(7, dtc.Items.Count);
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Get<IModuleDiagnosticsService>().ClearAsync(["vag:01"]));

        app.Get<SessionState>().IsExpertMode = true;
        app.Dialogs.Answer = false;                                         // confirmation declined
        await dtc.ClearCommand.ExecuteAsync(null);
        Assert.Equal(7, (await app.Get<IModuleDiagnosticsService>().ReadAsync(null, false)).Items.Count);
        app.Dialogs.Answer = true;
        await dtc.ClearCommand.ExecuteAsync(null);
        Assert.Empty(dtc.Items);
        Assert.True(dtc.IsEmpty);
    }

    [AvaloniaFact]
    public async Task Terminal_blocks_clearing_outside_expert_mode_for_module_makers()
    {
        using var app = new RealApp("vag");
        await app.ConnectAsync();
        await app.Get<IEcuSession>().OpenAsync("vag:01");
        var term = app.Page<TerminalViewModel>(PageId.Terminal);
        term.Input = "14 FF FF FF";
        await term.SendCommand.ExecuteAsync(null);
        Assert.True(term.Lines[^1].IsError);
        Assert.Equal(3, (await app.Get<IModuleDiagnosticsService>().ReadAsync("vag:01", false)).Items.Count);
    }

    [AvaloniaFact]
    public async Task Bmw_history_option_and_faults_that_come_back()
    {
        using var app = new RealApp("bmw");
        await app.ConnectAsync();
        var dtc = app.Page<DtcViewModel>(PageId.Dtcs);
        Assert.True(dtc.HasHistoryOption);
        await dtc.ReadAllCommand.ExecuteAsync(null);
        Assert.Equal(10, dtc.Items.Count);
        Assert.Contains(dtc.Items, i => i.Code == "930C21" && i.Module.StartsWith("01 "));
        dtc.IncludeHistory = true;
        await dtc.ReadAllCommand.ExecuteAsync(null);
        Assert.Equal(11, dtc.Items.Count);
        app.Get<SessionState>().IsExpertMode = true;
        await dtc.ClearCommand.ExecuteAsync(null);
        Assert.Equal("480A14", Assert.Single(dtc.Items).Code);
    }

    [AvaloniaFact]
    public async Task Switching_maker_closes_the_module_and_the_simulator()
    {
        using var app = new RealApp("vag");
        await app.ConnectAsync();
        await app.Get<IEcuSession>().OpenAsync("vag:15");
        var dtc = app.Page<DtcViewModel>(PageId.Dtcs);
        await dtc.ReadCommand.ExecuteAsync(null);
        Assert.Single(dtc.Items);
        app.Main.SelectedManufacturer = Bmw;
        await app.WaitAsync(() => app.Get<IConnectionService>().State == ConnectionState.Disconnected && dtc.Items.Count == 0);
        Assert.False(app.Get<IEcuSession>().IsLoaded);
        Assert.Null(app.Get<IEcuContext>().Ecu);
        Assert.Null(app.Get<SessionState>().CurrentEcu);
        await app.ConnectAsync();
        Assert.Equal("WBSJF0C50LCD12345", await app.Get<IModuleDiagnosticsService>().ReadVinAsync());
    }

    [AvaloniaFact]
    public void The_app_is_called_CK_Unified_Diag()
    {
        using var app = new RealApp();
        Assert.Equal("CK Unified Diag", app.Main.AppTitle);
        Assert.EndsWith(" - CK Unified Diag", app.Window.Title);
        var about = app.Page<AboutViewModel>(PageId.About);
        Assert.Equal("CK Unified Diag", about.AppName);
        Assert.Equal("v" + about.Version, app.Main.VersionText);
    }

    /// <summary>The way through the app with a VW group car and a BMW, as pictures for docs/screenshots.</summary>
    [AvaloniaFact]
    public async Task Screenshots()
    {
        using var app = new RealApp();
        var toasts = app.Get<INotificationService>();
        async Task Shot(string name) { await app.PumpAsync(400); toasts.Toasts.Clear(); await app.PumpAsync(50); app.Screenshot(name); }

        var dash = app.Page<DashboardViewModel>(PageId.Dashboard);
        await Shot("50-manufacturer-renault-default");
        var selector = app.Window.GetVisualDescendants().OfType<ComboBox>().First(c => c.Classes.Contains("maker"));
        selector.IsDropDownOpen = true;
        await Shot("51-manufacturer-selector");
        selector.IsDropDownOpen = false;
        await app.Main.SwitchManufacturerAsync(Vag);
        dash.Simulation = true;
        await dash.ConnectCommand.ExecuteAsync(null);
        await dash.Scan!.StartScanCommand.ExecuteAsync(null);
        await app.PumpAsync(200);
        var scroll = app.Window.GetVisualDescendants().OfType<DashboardView>().First().GetVisualDescendants().OfType<ScrollViewer>().First();
        scroll.Offset = new Avalonia.Vector(0, 580);
        await Shot("52-vag-scan");
        var browser = app.Page<EcuBrowserViewModel>(PageId.EcuBrowser);
        await app.WaitAsync(() => browser.Rows.Count > 0);
        browser.SelectedRow = browser.Rows.OfType<EcuEntry>().First(e => e.Address == "15");
        await Shot("53-vag-modules");
        await dash.Scan.Results[0].OpenCommand.ExecuteAsync(null);
        await Shot("54-vag-identification");
        var screens = app.Page<ScreensViewModel>(PageId.Screens);
        screens.SelectedNode = screens.Nodes.Last().Children[0];
        await Shot("55-vag-live-data");
        var graphs = app.Page<GraphsViewModel>(PageId.Graphs);
        foreach (var n in new[] { "Engine speed", "Air mass flow", "Fuel rail pressure" }) graphs.Parameters.First(p => p.Name == n).IsChecked = true;
        await graphs.StartCommand.ExecuteAsync(null);
        await app.PumpAsync(6000);
        await Shot("56-vag-graphs");
        await graphs.StopCommand.ExecuteAsync(null);
        var dtc = app.Page<DtcViewModel>(PageId.Dtcs);
        await dtc.ReadAllCommand.ExecuteAsync(null);
        dtc.SelectedItem = dtc.Items[0];
        await dtc.DetailsTask;
        await Shot("57-vag-dtcs-freeze-frame");
        app.Get<SessionState>().IsExpertMode = true;
        await Shot("58-vag-dtcs-expert");
        await dtc.ClearCommand.ExecuteAsync(null);
        await Shot("59-vag-dtcs-cleared");
        app.Get<SessionState>().IsExpertMode = false;

        await app.Get<IEcuSession>().OpenAsync("vag:03");
        await app.PumpAsync();
        app.Page<GraphsViewModel>(PageId.Graphs).Search = "wheel speed";
        foreach (var p in graphs.Parameters.Where(p => !p.Name.Contains("combined")).ToArray()) p.IsChecked = true;
        await graphs.StartCommand.ExecuteAsync(null);
        await app.PumpAsync(12000);
        await Shot("61-vag-abs-wheel-speeds");
        await graphs.StopCommand.ExecuteAsync(null);

        app.Get<IThemeService>().Apply("dark", "blue");
        await app.Main.SwitchManufacturerAsync(Bmw);
        await app.ConnectAsync();
        await dtc.ReadAllCommand.ExecuteAsync(null);
        await Shot("60-bmw-dtcs-dark");
    }

    [AvaloniaFact]
    public async Task Older_vw_is_scanned_read_cleared_in_expert_mode_and_plotted()
    {
        using var app = new RealApp("vag");
        var bus = Ddt4All.Manufacturers.Vag.VagSimulator.CreateOlderBus();
        ((ConnectionService)app.Get<IConnectionService>()).SimulatedBusOverride = () => bus;
        await app.ConnectAsync();
        var found = await Task.Run(() => app.Get<IScanService>().ScanAsync(new ScanRequest(), null, null, CancellationToken.None));
        var engine = found.Single(f => f.Href == "vag:tp01");
        Assert.Equal("TP2.0", engine.Protocol);
        Assert.Contains("R4 2,0L SIM", engine.IdentText);

        var dtc = app.Page<DtcViewModel>(PageId.Dtcs);
        await dtc.ReadAllCommand.ExecuteAsync(null);
        Assert.Contains(dtc.Items, i => i.Code == "P0420 (16804)" && i.IsActive);
        Assert.Contains(dtc.Items, i => i.Code == "00283 (011B)" && i.Description.StartsWith("Wheel speed sensor, front left"));
        await dtc.ClearCommand.ExecuteAsync(null);                              // not in expert mode: nothing is sent
        Assert.All(bus.Ecus.OfType<Ddt4All.Comms.Simulation.FakeVwTpEcu>(), e => Assert.DoesNotContain(e.Script.Received, r => r[0] == 0x14));
        app.Get<SessionState>().IsExpertMode = true;
        await dtc.ClearCommand.ExecuteAsync(null);
        Assert.Empty(dtc.Items);
        app.Get<SessionState>().IsExpertMode = false;

        // the generated screen reads the unit
        await app.Get<IEcuSession>().OpenAsync("vag:tp01");
        var rsp = await Task.Run(() => app.Get<IEcuSession>().Transport!.RequestAsync(new byte[] { 0x1A, 0x9B }).AsTask());
        Assert.Equal(0x5A, rsp[0]);

        // wheel speeds of the ABS on the graph
        await app.Get<IEcuSession>().OpenAsync("vag:tp03");
        await app.PumpAsync();
        var graphs = app.Page<GraphsViewModel>(PageId.Graphs);
        graphs.Search = "wheel speed";
        Assert.Equal(4, graphs.Parameters.Count);
        foreach (var p in graphs.Parameters.ToArray()) p.IsChecked = true;
        await graphs.StartCommand.ExecuteAsync(null);
        await app.WaitAsync(() => graphs.Parameters.All(p => p.Current.EndsWith(" km/h")));
        await graphs.StopCommand.ExecuteAsync(null);
    }
}
