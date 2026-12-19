using Ddt4All.Comms.Elm;
using Ddt4All.Comms.Simulation;

namespace Ddt4All.Comms.Tests;

public class VwTpTests
{
    private const string Long = "5A9B" + "334330393037353330442020" + "30303130" + "0011223344556677889900" + "45434D2053494D554C41544F52";

    private static EcuScript Script() => new EcuScript().On("1089", "5089").On("1A9B", Long).On("1802FF00", "5800").On("14FF00", "54FF00");
    private static EcuAddress At(byte a) => new() { Name = "m", Protocol = EcuProtocol.VwTp20, FuncAddress = a, StartSession = new byte[] { 0x10, 0x89 } };

    private static async Task RunAsync(FakeVwTpEcu ecu, Func<ElmTransport, SimulatedElm, Task> test, SimulatedElmOptions? options = null)
    {
        options ??= new SimulatedElmOptions();
        options.PadsFrames = true;
        var bus = new SimulatedBus().Add(ecu).Add(new FakeCanEcu("uds", 0x7E0, 0x7E8, new EcuScript().On("3E", "7E00")));
        var (host, device) = SimulatedElm.Create(bus, options);
        await using var elm = await ElmTransport.ConnectAsync(host, new ElmOptions { RequestTimeout = TimeSpan.FromSeconds(3), PendingTimeout = TimeSpan.FromSeconds(2) });
        try { await test(elm, device); }
        finally { await device.DisposeAsync(); }
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task Long_answers_arrive_whole_and_the_module_sees_no_mistakes(bool variableLength)
    {
        var ecu = new FakeVwTpEcu("engine", 1, Script());
        await RunAsync(ecu, async (elm, device) =>
        {
            await elm.ConnectEcuAsync(At(1));
            for (int i = 0; i < 12; i++) Assert.Equal(Long, Hex.ToString(await elm.RequestAsync(Hex.Parse("1A9B"))));   // sequence numbers wrap
            Assert.Equal("5800", Hex.ToString(await elm.RequestAsync(Hex.Parse("1802FF00"))));
            Assert.Equal(1, ecu.ChannelsOpened);
            // back to ordinary CAN: the channel is closed and frames are normal again
            await elm.ConnectEcuAsync(EcuAddress.Can("uds", "7E0", "7E8"));
            Assert.False(ecu.IsOpen);
            Assert.Equal("7E00", Hex.ToString(await elm.RequestAsync(Hex.Parse("3E00"))));
        }, new SimulatedElmOptions { SupportsVariableLength = variableLength });
        Assert.Empty(ecu.Violations);
        Assert.Equal("1089", Hex.ToString(ecu.Script.Received[0]));
    }

    [Fact]
    public async Task Nobody_at_the_address_is_a_timeout()
    {
        await RunAsync(new FakeVwTpEcu("engine", 1, Script()), async (elm, _) =>
        {
            await Assert.ThrowsAsync<EcuTimeoutException>(async () => await elm.ConnectEcuAsync(At(2)));
            await elm.ConnectEcuAsync(At(1));
        });
    }

    [Fact]
    public async Task Refused_channel_is_reported()
    {
        await RunAsync(new FakeVwTpEcu("x", 5, Script()) { RefuseSetup = 0xD7 }, async (elm, _) =>
            Assert.Contains("refused", (await Assert.ThrowsAsync<ProtocolException>(async () => await elm.ConnectEcuAsync(At(5)))).Message));
    }

    [Fact]
    public async Task Lost_channel_is_opened_again()
    {
        var ecu = new FakeVwTpEcu("engine", 1, Script());
        await RunAsync(ecu, async (elm, _) =>
        {
            await elm.ConnectEcuAsync(At(1));
            ecu.DropChannel();
            Assert.Equal("5800", Hex.ToString(await elm.RequestAsync(Hex.Parse("1802FF00"))));
            Assert.Equal(2, ecu.ChannelsOpened);
            Assert.Equal(2, ecu.Script.Received.Count(r => r[0] == 0x10));      // session started again too
        });
    }

    [Fact]
    public async Task A_request_that_changes_something_is_not_repeated()
    {
        var ecu = new FakeVwTpEcu("engine", 1, Script().Silent("14"));
        await RunAsync(ecu, async (elm, _) =>
        {
            await elm.ConnectEcuAsync(At(1));
            await Assert.ThrowsAsync<EcuTimeoutException>(async () => await elm.RequestAsync(Hex.Parse("14")));
            Assert.Equal(1, ecu.Script.Received.Count(r => r[0] == 0x14));
        });
    }

    [Fact]
    public async Task Response_pending_and_channel_test_are_handled()
    {
        var ecu = new FakeVwTpEcu("engine", 1, Script().Pending("1800", 2, "580102990060", TimeSpan.FromMilliseconds(1200))) { TestsChannel = true };
        await RunAsync(ecu, async (elm, _) =>
        {
            await elm.ConnectEcuAsync(At(1));
            Assert.Equal("580102990060", Hex.ToString(await elm.RequestAsync(Hex.Parse("1800FF00"))));
            Assert.Equal(Long, Hex.ToString(await elm.RequestAsync(Hex.Parse("1A9B"))));
        });
        Assert.Empty(ecu.Violations);
    }

    [Fact]
    public async Task Module_that_ignores_our_block_size_still_works()
    {
        var ecu = new FakeVwTpEcu("engine", 1, Script()) { FixedBlockSize = 15 };
        await RunAsync(ecu, async (elm, _) =>
        {
            await elm.ConnectEcuAsync(At(1));
            Assert.Equal(Long, Hex.ToString(await elm.RequestAsync(Hex.Parse("1A9B"))));
            Assert.Equal(Long, Hex.ToString(await elm.RequestAsync(Hex.Parse("1A9B"))));
        });
        Assert.Equal(2, ecu.ChannelsOpened);
    }

    [Fact]
    public void Frames_match_the_published_trace()
    {
        Assert.Equal("01C00010000301", Hex.ToString(VwTp.Setup(1)));
        Assert.Equal((0x740u, 0x300u), VwTp.ParseSetup(Hex.Parse("00D00003400701")));
        Assert.Equal("1000021089", Hex.ToString(VwTp.Segment(Hex.Parse("1089"), 0).Single()));
        Assert.Equal("1100022101", Hex.ToString(VwTp.Segment(Hex.Parse("2101"), 1).Single()));
    }
}
