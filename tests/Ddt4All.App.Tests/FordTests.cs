using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Ddt4All.App.Models;
using Ddt4All.App.Services;
using Ddt4All.App.Services.Real;
using Ddt4All.App.ViewModels;
using Ddt4All.App.ViewModels.Ford;
using Ddt4All.App.ViewModels.Graphs;
using Ddt4All.App.ViewModels.Screens;
using Ddt4All.App.Views;
using Ddt4All.Comms.Elm;
using Ddt4All.Manufacturers;
using Ddt4All.Manufacturers.Ford;
using Ddt4All.Manufacturers.Ford.Vehicle;
using RealApp = Ddt4All.App.Tests.ManufacturerTests.RealApp;

namespace Ddt4All.App.Tests;

/// <summary>Ford through the real services, pages and the built-in simulator.</summary>
public class FordTests
{
    private static ManufacturerProfile Ford => ManufacturerRegistry.Get(ManufacturerId.Ford);
    private static readonly PageId[] FordPages = [PageId.FordCoding, PageId.FordService, PageId.FordCapture];

    private static byte[] Ask(RealApp app, string module, params byte[] request) =>
        Task.Run(() => app.Get<FordService>().RunAsync(Ford.FindModule(module)!, async s => await s.RequestAsync(request))).GetAwaiter().GetResult();

    [AvaloniaFact]
    public async Task Ford_pages_come_and_go_with_the_maker()
    {
        using var app = new RealApp();
        Assert.DoesNotContain(app.Main.MainItems, i => FordPages.Contains(i.Id));
        var dash = app.Page<DashboardViewModel>(PageId.Dashboard);
        Assert.False(dash.Ford!.IsVisible);
        await app.Main.SwitchManufacturerAsync(Ford);
        await app.PumpAsync();
        Assert.Equal(FordPages, app.Main.MainItems.Where(i => FordPages.Contains(i.Id)).Select(i => i.Id));
        Assert.True(dash.Ford.IsVisible);
        Assert.True(app.Get<SessionState>().IsSafeRequest(0x01));
        Assert.False(app.Get<SessionState>().IsSafeRequest(0x14));
        Assert.False(app.Get<SessionState>().IsSafeRequest(0x2E));
        app.Page<FordCodingViewModel>(PageId.FordCoding);
        await app.Main.SwitchManufacturerAsync(ManufacturerRegistry.Default);
        Assert.Equal(PageId.Dashboard, app.Main.CurrentPage!.Id);
        Assert.DoesNotContain(app.Main.MainItems, i => FordPages.Contains(i.Id));
        Assert.False(app.Get<SessionState>().IsSafeRequest(0x01));
    }

    [AvaloniaFact]
    public async Task Scan_faults_and_values()
    {
        using var app = new RealApp("ford");
        await app.ConnectAsync();
        var dash = app.Page<DashboardViewModel>(PageId.Dashboard);
        await dash.Scan!.StartScanCommand.ExecuteAsync(null);
        await app.PumpAsync();
        Assert.Equal(6, dash.Scan.Results.Count);
        Assert.Contains("VIN " + FordSimulator.Vin, dash.Scan.StatusText);
        var bcm = dash.Scan.Results.Single(r => r.Address == "726");
        Assert.Equal("MS-CAN", bcm.Protocol);
        Assert.Contains("MS-CAN 726 -> 72E", bcm.Ident);
        Assert.Contains("2020", dash.Ford!.VehicleText);

        var dtc = app.Page<DtcViewModel>(PageId.Dtcs);
        await dtc.ReadAllCommand.ExecuteAsync(null);
        Assert.Contains(dtc.Items, i => i.Code == "P0171-00" && i.Module.Contains("PCM"));
        dtc.SelectedItem = dtc.Items.First(i => i.Code == "P0171-00");
        await dtc.DetailsTask;
        Assert.NotEqual("", dtc.DetailsText);

        await dash.Scan.Results.Single(r => r.Address == "7E0").OpenCommand.ExecuteAsync(null);
        await app.PumpAsync();
        var graphs = app.Page<GraphsViewModel>(PageId.Graphs);
        graphs.Parameters.First(p => p.Name == "Engine speed").IsChecked = true;
        await graphs.StartCommand.ExecuteAsync(null);
        await app.WaitAsync(() => graphs.Parameters.First(p => p.Name == "Engine speed").Current.EndsWith("rpm"));
        await graphs.StopCommand.ExecuteAsync(null);
    }

    [AvaloniaFact]
    public async Task Choosing_a_model_adds_its_values_to_the_open_module()
    {
        using var app = new RealApp("ford");
        await app.ConnectAsync();
        var card = app.Page<DashboardViewModel>(PageId.Dashboard).Ford!;
        await app.WaitAsync(() => card.Models.Count > 1);
        var session = app.Get<IEcuSession>();
        await session.OpenAsync("ford:726");
        int before = session.Ecu!.Requests.Count;
        card.SelectedModel = card.Models.Single(m => m.Id == "obdb-Ford-F-150");
        await app.PumpAsync();
        Assert.True(session.Ecu!.Requests.Count > before);
        Assert.Contains("OBDb", card.ModelCredit);
        Assert.Equal("obdb-Ford-F-150", app.Get<ISettingsService>().Current.Ford.Model);
        card.SelectedModel = card.Models[0];
        await app.PumpAsync();
        Assert.Equal(before, session.Ecu!.Requests.Count);
    }

    [AvaloniaFact]
    public async Task Vin_lookup_asks_first_and_chooses_the_model()
    {
        using var app = new RealApp("ford");
        await app.ConnectAsync();
        int asked = 0;
        var card = new FordVehicleViewModel(app.Get<FordPageServices>(), _ => { asked++; return Task.FromResult(new VehicleDetails("FORD", "F-150", 2020, null, null, null, null, null, null, null)); });
        Assert.False(card.LookUpCommand.CanExecute(null));
        await app.Get<IModuleDiagnosticsService>().ReadVinAsync();
        await app.PumpAsync();
        app.Dialogs.Answer = false;
        await card.LookUpCommand.ExecuteAsync(null);
        Assert.Equal(0, asked);
        app.Dialogs.Answer = true;
        await card.LookUpCommand.ExecuteAsync(null);
        await app.PumpAsync();
        Assert.Equal(1, asked);
        Assert.Equal("obdb-Ford-F-150", app.Get<FordService>().Profile.SignalSet!.Id);
        Assert.Equal(2020, app.Get<FordService>().Profile.ModelYear);
    }

    [AvaloniaFact]
    public async Task Coding_is_read_changed_backed_up_and_verified()
    {
        using var app = new RealApp("ford");
        await app.ConnectAsync();
        var page = app.Page<FordCodingViewModel>(PageId.FordCoding);
        page.SelectedModule = page.Modules.First(m => m.Module.Key == "7D0");
        await page.Config.ReadCommand.ExecuteAsync(null);
        Assert.Equal("apim-sync3", page.Config.Definition!.Id);
        var cam = page.Config.Rows.Single(r => r.Field?.Name == "Rear Camera").Field!;
        cam.SelectedOption = cam.Options.First(o => o.Value == 0);
        Assert.Equal(1, page.Config.ChangeCount);

        Assert.False(page.Config.ApplyCommand.CanExecute(null));                // safe mode
        await page.Config.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(0x0A, Ask(app, "7D0", 0x22, 0xDE, 0x00)[3]);
        app.Get<SessionState>().IsExpertMode = true;
        await app.PumpAsync();
        app.Dialogs.Answer = false;                                             // confirmation declined
        await page.Config.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(0x0A, Ask(app, "7D0", 0x22, 0xDE, 0x00)[3]);
        app.Dialogs.Answer = true;
        await page.Config.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("verified", page.Config.Message);
        Assert.Equal(0x08, Ask(app, "7D0", 0x22, 0xDE, 0x00)[3]);
        Assert.Equal(0, page.Config.ChangeCount);

        // the backup puts the old value back
        page.RefreshBackups();
        page.SelectedModule = page.Modules.First();
        page.UseBackupCommand.Execute(Assert.Single(page.Backups));
        Assert.Equal("7D0", page.SelectedModule!.Module.Key);
        await page.WriteCommand.ExecuteAsync(null);                             // a preview comes first
        await page.PreviewCommand.ExecuteAsync(null);
        Assert.Equal(0x08, Ask(app, "7D0", 0x22, 0xDE, 0x00)[3]);
        await page.WriteCommand.ExecuteAsync(null);
        Assert.Equal(0x0A, Ask(app, "7D0", 0x22, 0xDE, 0x00)[3]);
    }

    [AvaloniaFact]
    public async Task A_file_of_another_module_is_not_written()
    {
        using var app = new RealApp("ford");
        await app.ConnectAsync();
        app.Get<SessionState>().IsExpertMode = true;
        var page = app.Page<FordCodingViewModel>(PageId.FordCoding);
        page.SelectedModule = page.Modules.First(m => m.Module.Key == "726");
        page.Config.OpenText("7D0-01-01 0000 0000 00D6\n", "x.txt");
        page.Config.Rows.First(r => r.IsField).Field!.TextValue = "01";
        await page.Config.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("Nothing was written", page.Config.Message);
        Assert.Empty(page.Backups);
        Assert.Equal(0x01, Ask(app, "726", 0x22, 0xDE, 0x00)[3]);
    }

    [AvaloniaFact]
    public async Task Service_functions_need_expert_mode()
    {
        using var app = new RealApp("ford");
        await app.ConnectAsync();
        var page = app.Page<FordServiceViewModel>(PageId.FordService);
        page.Selected = page.Items.Single(p => p.Id == "bms-reset");
        Assert.Contains("726", page.TargetText);
        await page.PreviewCommand.ExecuteAsync(null);
        Assert.Contains("nothing was sent", page.Result);
        Assert.False(page.RunCommand.CanExecute(null));
        await page.RunCommand.ExecuteAsync(null);
        Assert.Contains("nothing was sent", page.Result);
        app.Get<SessionState>().IsExpertMode = true;
        await app.PumpAsync();
        Assert.True(page.RunCommand.CanExecute(null));
        await page.RunCommand.ExecuteAsync(null);
        Assert.True(page.ResultOk, page.Result);
        Assert.Contains(page.Output, o => o.Contains("71 01 20 1A"));
    }

    [AvaloniaFact]
    public async Task A_capture_becomes_a_procedure_on_the_service_page()
    {
        using var app = new RealApp("ford");
        var page = app.Page<FordCaptureViewModel>(PageId.FordCapture);
        page.OpenText("> ATCAF0\n< OK\n> ATSH 726\n< OK\n# my reset\n> 021003\n< 02 50 03\n> 0431 01 20 1A\n< 04 71 01 20 1A\n> 021001\n< 02 50 01\n", "t.txt");
        Assert.True(page.HasRows);
        await page.ExportProcedureCommand.ExecuteAsync(null);
        var service = app.Page<FordServiceViewModel>(PageId.FordService);
        Assert.Contains(service.Items, p => p.Name == "my reset" && p.Module == 0x726);

        page.UseSimulator = true; page.ListenPort = 0;
        await page.StartCommand.ExecuteAsync(null);
        Assert.True(page.IsRunning, page.Message);
        await page.StopCommand.ExecuteAsync(null);
        Assert.False(page.IsRunning);
    }

    [Theory]
    [InlineData(null, "elm327", MsCanAccess.None)]
    [InlineData(null, "vlinker", MsCanAccess.None)]
    [InlineData(null, "obdlink_ex", MsCanAccess.Automatic)]
    [InlineData("off", "obdlink_ex", MsCanAccess.None)]
    [InlineData("manual", "elm327", MsCanAccess.Manual)]
    [InlineData("automatic", "vlinker", MsCanAccess.Automatic)]
    public void Ms_can_is_used_only_where_the_adapter_can(string? setting, string profile, MsCanAccess expected) =>
        Assert.Equal(expected, ConnectionService.ResolveBusAccess(setting, profile));

    [AvaloniaFact]
    public async Task The_switch_question_reaches_the_user_and_a_skipped_bus_is_reported()
    {
        using var app = new RealApp("ford");
        await app.ConnectAsync();
        var bus = ModuleBus.For(app.Get<IConnectionService>().AddressableTransport!);
        bus.MsCan = MsCanAccess.Manual;
        app.Dialogs.Answer = false;
        var scan = app.Page<DashboardViewModel>(PageId.Dashboard).Scan!;
        await scan.StartScanCommand.ExecuteAsync(null);
        await app.PumpAsync();
        Assert.Equal(3, scan.Results.Count);
        Assert.Contains("MS-CAN", scan.StatusText);
    }

    [AvaloniaFact]
    public async Task A_declined_switch_is_asked_once_per_run_over_all_modules()
    {
        using var app = new RealApp("ford");
        await app.ConnectAsync();
        var service = app.Get<IModuleDiagnosticsService>();
        await Task.Run(() => service.ScanAsync(false, null, null, CancellationToken.None));
        await Task.Run(() => service.ReadAsync("ford:7E0", false));            // back on HS-CAN
        int asked = 0;
        var bus = ModuleBus.For(app.Get<IConnectionService>().AddressableTransport!);
        bus.MsCan = MsCanAccess.Manual;
        bus.AskForSwitch = (_, _) => { asked++; return Task.FromResult(false); };
        var report = await Task.Run(() => service.ReadAsync(null, false));
        Assert.Equal(3, report.ModulesRead);
        Assert.Single(report.Problems);
        Assert.Equal(1, asked);

        app.Get<SessionState>().IsExpertMode = true;
        var refused = await Task.Run(() => service.ClearAsync(["ford:726", "ford:720", "ford:760"]));
        Assert.Equal(2, refused.Count);                                        // each one that was not cleared is named
        Assert.InRange(asked, 1, 2);                                           // the bus remembers the answer for a while
    }

    /// <summary>Pictures for docs/screenshots.</summary>
    [AvaloniaFact]
    public async Task Screenshots()
    {
        using var app = new RealApp("ford");
        var toasts = app.Get<INotificationService>();
        async Task Shot(string name) { await app.PumpAsync(400); toasts.Toasts.Clear(); await app.PumpAsync(50); app.Screenshot(name); }
        var dash = app.Page<DashboardViewModel>(PageId.Dashboard);
        await app.WaitAsync(() => dash.Ford!.Models.Count > 1);
        dash.Simulation = true;
        await dash.ConnectCommand.ExecuteAsync(null);
        await dash.Scan!.StartScanCommand.ExecuteAsync(null);
        dash.Ford!.SelectedModel = dash.Ford.Models.Single(m => m.Id == "obdb-Ford-F-150");
        await app.PumpAsync(200);
        var scroll = app.Window.GetVisualDescendants().OfType<DashboardView>().First().GetVisualDescendants().OfType<ScrollViewer>().First();
        scroll.Offset = new Avalonia.Vector(0, 480);
        await Shot("70-ford-vehicle");
        scroll.Offset = new Avalonia.Vector(0, 1100);
        await Shot("71-ford-scan");
        await dash.Scan.Results.Single(r => r.Address == "7E0").OpenCommand.ExecuteAsync(null);
        var screens = app.Page<ScreensViewModel>(PageId.Screens);
        screens.SelectedNode = screens.Nodes.Skip(1).First().Children[0];
        await Shot("72-ford-live-data");
        screens.SelectedNode = screens.Nodes.Skip(2).First().Children[0];
        await app.PumpAsync(1500);
        await Shot("73-ford-model-values");
        var dtc = app.Page<DtcViewModel>(PageId.Dtcs);
        await dtc.ReadAllCommand.ExecuteAsync(null);
        dtc.SelectedItem = dtc.Items[0];
        await dtc.DetailsTask;
        await Shot("74-ford-dtcs");
        var coding = app.Page<FordCodingViewModel>(PageId.FordCoding);
        coding.SelectedModule = coding.Modules.First(m => m.Module.Key == "7D0");
        await coding.Config.ReadCommand.ExecuteAsync(null);
        var cam = coding.Config.Rows.Single(r => r.Field?.Name == "Rear Camera").Field!;
        cam.SelectedOption = cam.Options.First(o => o.Value == 0);
        await Shot("75-ford-coding");
        coding.LoadText(coding.Config.SaveText(), "example.txt");
        coding.SelectedTab = 1;
        await Shot("76-ford-as-built");
        coding.SelectedTab = 2;
        await Shot("77-ford-raw-did");
        var service = app.Page<FordServiceViewModel>(PageId.FordService);
        service.Selected = service.Items.Single(p => p.Id == "bms-reset");
        await service.PreviewCommand.ExecuteAsync(null);
        await Shot("78-ford-service");
        await app.Get<IConnectionService>().DisconnectAsync();
        var capture = app.Page<FordCaptureViewModel>(PageId.FordCapture);
        capture.OpenText("> ATCAF0\n< OK\n> ATSH 7E0\n< OK\n> 0322F188\n< 03 7F 22 31\n# battery reset\n> ATSH 726\n< OK\n> 021003\n< 02 50 03\n> 0431 01 20 1A\n< 04 71 01 20 1A\n> 021001\n< 02 50 01\n", "example.txt");
        await Shot("79-ford-capture");
        app.Get<IThemeService>().Apply("dark", "blue");
        coding.SelectedTab = 0;
        app.Page<FordCodingViewModel>(PageId.FordCoding);
        await Shot("80-ford-coding-dark");
        app.Get<IThemeService>().Apply("light", "blue");
    }
}
