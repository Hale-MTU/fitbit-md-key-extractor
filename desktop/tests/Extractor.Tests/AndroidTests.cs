using Extractor.Android;

namespace Extractor.Tests;

public sealed class AndroidTests : IDisposable
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private readonly FakeComputer _computer = new FakeComputer().InstallTools();

    public void Dispose() => _computer.Dispose();

    [Fact]
    public void ReadsTheListOfDevices()
    {
        var devices = Adb.Parse("""
            * daemon not running; starting now at tcp:5037
            * daemon started successfully
            List of devices attached
            emulator-5554          device product:sdk model:sdk_gphone64_x86_64 device:emu64xa transport_id:1
            adb-25AB-VTp (2)._adb-tls-connect._tcp device product:raven model:Pixel_6_Pro device:raven transport_id:2
            R58M                   unauthorized usb:1-1 transport_id:3
            0123                   no permissions (user in plugdev group; are your udev rules wrong?); see [http://x] usb:1-2 transport_id:4
            """);

        Assert.Equal(
        [
            new AdbDevice("emulator-5554", PhoneState.Ready, "sdk gphone64 x86 64"),
            new AdbDevice("adb-25AB-VTp (2)._adb-tls-connect._tcp", PhoneState.Ready, "Pixel 6 Pro"),
            new AdbDevice("R58M", PhoneState.Unauthorized, "R58M"),
            new AdbDevice("0123", PhoneState.NoPermission, "0123"),
        ], devices);
        Assert.True(devices[0].IsEmulator);
    }

    [Fact]
    public async Task LeavesAnotherEmulatorAlone()
    {
        _computer.Emulators[5554] = "somebody-elses";

        Assert.Null(await _computer.Engine.Emulator.FindAsync(Ct));
        var emulator = await _computer.Engine.Emulator.StartAsync(_ => { }, Ct);
        await _computer.Engine.Emulator.StopAsync();

        Assert.NotEqual("emulator-5554", emulator.Serial);
        Assert.Equal(["somebody-elses"], _computer.Emulators.Values);
        Assert.All(_computer.Calls.Where(call => call.Contains("-s emulator-5554")), call => Assert.EndsWith("emu avd name", call));
    }

    [Fact]
    public async Task MakesTheEmulatorOnceAndShowsItsScreenHere()
    {
        var emulator = _computer.Engine.Emulator;
        Assert.False(emulator.Exists);

        await emulator.StartAsync(_ => { }, Ct);

        Assert.True(emulator.Exists);
        Assert.NotNull(emulator.Screen);
        Assert.Contains("hw.keyboard = yes", await File.ReadAllLinesAsync(Path.Combine(_computer.Options.AvdHome, "fitbit.avd", "config.ini"), Ct));
        var start = Assert.Single(_computer.Calls, call => call.StartsWith("emulator "));
        // Whoever reaches the screen's port could read a password off it.
        Assert.Contains("-no-window", start);
        Assert.Contains("-grpc-use-token", start);

        await emulator.StopAsync();
        Assert.Null(emulator.Screen);
        await emulator.StartAsync(_ => { }, Ct);
        Assert.Single(_computer.Calls, call => call.Contains("create avd"));
    }

    [Fact]
    public async Task DoesNotStopAnEmulatorItDidNotStart()
    {
        _computer.StartEmulator();
        await _computer.Engine.Emulator.StartAsync(_ => { }, Ct);

        await _computer.Engine.Emulator.StopAsync();

        Assert.Single(_computer.Emulators);
        Assert.Null(_computer.Engine.Emulator.Screen);
    }

    [Fact]
    public async Task SaysWhatTheEmulatorSaidWhenItDies()
    {
        _computer.EmulatorDiesSaying = "ERROR | x86_64 emulation currently requires hardware acceleration!";

        var error = await Assert.ThrowsAsync<ExtractorException>(() => _computer.Engine.Emulator.StartAsync(_ => { }, Ct));

        Assert.Contains("requires hardware acceleration", error.Message);
        Assert.False(_computer.Engine.Emulator.StartedHere);
    }

    [Fact]
    public void TakesAPortWithTheOneAfterItFree()
    {
        Assert.Equal(5554, Emulator.FreePort(new HashSet<int>()));
        Assert.Equal(5558, Emulator.FreePort(new HashSet<int> { 5554, 5557 }));
    }

    [Fact]
    public void TakesTheTokenOfItsOwnEmulatorOnly()
    {
        string[] lines = ["port.serial=5554", "grpc.port=8554", "grpc.token=secret"];

        Assert.Equal("secret", Emulator.TokenIn(lines, 8554));
        Assert.Null(Emulator.TokenIn(lines, 855));
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("~", true)]
    [InlineData(" ", true)]
    [InlineData("ñ", false)]
    [InlineData("€", false)]
    [InlineData("ab", false)]
    [InlineData("\n", false)]
    public void PressesOnlyWhatIsOnTheEmulatorsKeyboard(string text, bool isKey) => Assert.Equal(isKey, EmulatorScreen.IsKey(text));

    [Fact]
    public void LeavesThePhoneItselfOutOfTheTrackers() => Assert.Equal(
        [new Tracker("A1", "Charge 6"), new Tracker("B2", "My | tracker")],
        StockApp.Parse("Z9|MobileTrack\nA1|Charge 6\r\nB2|My | tracker\n|\n"));

    [Fact]
    public async Task NeverMakesTheAppsDatabase()
    {
        _computer.StartEmulator();

        await _computer.Engine.App.TrackersAsync(_computer.Engine.Adb.On("emulator-5554"), Ct);

        var query = Assert.Single(_computer.Calls, call => call.Contains("sqlite3"));
        Assert.Contains("-readonly", query);
        Assert.Contains("[ -f /data/data/com.fitbit.FitbitMobile/databases/device_database ] &&", query);
    }

    [Fact]
    public void QuotesAWordForTheDevicesShell() => Assert.Equal(@"'it'\''s; rm'", AdbTarget.Quote("it's; rm"));
}
