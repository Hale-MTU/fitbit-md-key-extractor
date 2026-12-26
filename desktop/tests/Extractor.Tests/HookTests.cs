using Extractor.Android;
using Extractor.Hooks;
using Extractor.Keys;
using Extractor.TrackerSetup;

namespace Extractor.Tests;

public sealed class HookTests : IDisposable
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly Tracker Charge = new("TRACKER1", "Charge 6");
    private readonly FakeComputer _computer = new FakeComputer().InstallTools().StartEmulator().ConnectPhone();

    private AdbTarget Emulator => _computer.Engine.Adb.On("emulator-5554");

    private AdbTarget Phone => _computer.Engine.Adb.On("PHONE1");

    public void Dispose() => _computer.Dispose();

    [Fact]
    public async Task GetsTheKeyInTheFormAppsTake()
    {
        var keys = await _computer.Engine.Keys.ExtractAsync(Emulator, [Charge], Ct);

        Assert.Equal($"MD-1234ABCD-00000000:{FakeComputer.Mobile}", Assert.Single(Assert.Single(keys).Keys).ToString());
        Assert.Equal($"# device Charge 6 (encodedId TRACKER1)\nMD-1234ABCD-00000000:{FakeComputer.Mobile}\n\n", TrackerKeys.FileOf(keys));
    }

    [Fact]
    public async Task FillsInEveryPlaceOfTheHooks()
    {
        await _computer.Engine.Keys.ExtractAsync(Emulator, [Charge, new Tracker("T2", "It's \"mine\"")], Ct);
        await _computer.Engine.Answerer.AnswerAsync(Emulator, Charge, [1, 2, 3], Ct);

        Assert.All(_computer.Hooks, hook => Assert.DoesNotContain("__", string.Join('\n', hook.Split('\n').Where(line => !line.StartsWith("//")))));
        Assert.Contains("var REQUEST = 'AQID';", _computer.Hooks[1]);
        Assert.Contains("var NAME = 'Charge 6';", _computer.Hooks[1]);
        Assert.Contains("var DRY_RUN = false;", _computer.Hooks[1]);
    }

    [Fact]
    public async Task LeavesNothingBehindAndTellsNoSecrets()
    {
        await _computer.Engine.Keys.ExtractAsync(Emulator, [Charge], Ct);
        await _computer.Engine.Answerer.AnswerAsync(Emulator, Charge, [1, 2, 3], Ct);

        Assert.DoesNotContain(_computer.EmulatorFiles.Keys, file => file.EndsWith(".js"));
        Assert.DoesNotContain(FakeComputer.AnswerFile, _computer.EmulatorFiles.Keys);
        Assert.Equal(2, _computer.Calls.Count(call => call.Contains("kill 4321")));
        Assert.DoesNotContain(FakeComputer.Mobile, string.Join('\n', _computer.Log.Concat(_computer.Calls)));
    }

    [Fact]
    public async Task CleansUpAfterAHookThatDoesNotRun()
    {
        _computer.Hook = _ => ["!Failed to attach: process not found"];

        var error = await Assert.ThrowsAsync<ExtractorException>(() => _computer.Engine.Keys.ExtractAsync(Emulator, [Charge], Ct));

        Assert.Contains("process not found", error.Message);
        Assert.DoesNotContain(_computer.EmulatorFiles.Keys, file => file.EndsWith(".js"));
    }

    [Fact]
    public async Task GivesUpOnAHookThatSaysNothing()
    {
        _computer.Hook = _ => null;
        var hooks = new HookRunner(_computer.Engine.Tools, _computer.Engine.App, _computer.Engine.Log);

        var error = await Assert.ThrowsAsync<ExtractorException>(() => hooks.RunAsync(Emulator, "", TimeSpan.FromMilliseconds(200), Ct));

        Assert.Contains("did not answer", error.Message);
    }

    [Theory]
    [InlineData("""{"type":"send","payload":"READY|5"}""", "READY|5")]
    [InlineData("""{"type":"error","description":"x"}""", null)]
    [InlineData("""{"type":"send","payload":{"a":1}}""", null)]
    [InlineData("{broken", null)]
    [InlineData("Failed to attach", null)]
    public void ReadsWhatAHookSends(string line, string? message) => Assert.Equal(message, HookRunner.MessageOf(line));

    [Fact]
    public void GivesEachTrackerItsOwnKeys()
    {
        var secret = Convert.ToBase64String(new byte[16]);
        Tracker[] trackers = [new("A", "One"), new("B", "Two"), new("C", "None")];

        var keys = KeyExtractor.Read(
        [
            ["DEV", "A", "One"], ["KEY", "MOBILE_DATA", "1", secret], ["KEY", "MOBILE_DATA", "1", secret], ["KEY", "OTHER", "9", secret],
            ["DEV", "B", "Two"], ["KEY", "MOBILE_DATA", "2", secret], ["KEY", "MOBILE_DATA", "3", "c2hvcnQ="],
            ["DEV", "C", "None"], ["FAIL", "C", "404"],
        ], trackers);

        Assert.Equal([[1u], [2u], []], keys.Select(one => one.Keys.Select(key => key.Id).ToArray()));
        Assert.DoesNotContain("None", TrackerKeys.FileOf(keys));
    }

    [Theory]
    [InlineData("ERR", "not built the way")]
    [InlineData("FAIL", "could not get the key: x|y")]
    public void SaysWhyThereIsNoKey(string kind, string reason)
    {
        string[] message = kind == "ERR" ? ["ERR", "x", "y"] : ["FAIL", "TRACKER1", "x", "y"];

        Assert.Contains(reason, Assert.Throws<ExtractorException>(() => KeyExtractor.Read([["DEV", "TRACKER1"], message], [Charge])).Message);
    }

    [Fact]
    public async Task BringsTheAnswerWhole() =>
        Assert.Equal(FakeComputer.Answer, await _computer.Engine.Answerer.AnswerAsync(Emulator, Charge, [1], Ct));

    [Fact]
    public async Task RefusesAnAnswerThatWasCutShort()
    {
        _computer.EmulatorFiles[FakeComputer.AnswerFile] = FakeComputer.Answer[..^1];

        await Assert.ThrowsAsync<ExtractorException>(() => _computer.Engine.Answerer.AnswerAsync(Emulator, Charge, [1], Ct));
    }

    [Theory]
    [InlineData("/data/system/users.xml")]
    [InlineData("/data/user/0/com.fitbit.FitbitMobile/cache/../databases/x")]
    [InlineData("/data/user/0/com.fitbit.FitbitMobile/cache/..")]
    [InlineData("/data/user/0/com.fitbit.FitbitMobile/cache/")]
    public void TakesAnAnswerFromTheAppsCacheOnly(string file) =>
        Assert.Throws<ExtractorException>(() => SetupAnswerer.AnswerOf([["ANSWER", file, "5"]], "com.fitbit.FitbitMobile"));

    [Fact]
    public async Task ChecksWithoutSendingAnything()
    {
        await _computer.Engine.Answerer.CheckAsync(Emulator, Charge, Ct);

        Assert.Contains("var DRY_RUN = true;", Assert.Single(_computer.Hooks));
    }

    [Fact]
    public async Task LetsNoNameIntoTheHookThatCouldBeCode()
    {
        await Assert.ThrowsAsync<ExtractorException>(() => _computer.Engine.Answerer.CheckAsync(Emulator, new Tracker("A", "x'; send('y"), Ct));

        Assert.Empty(_computer.Hooks);
    }

    [Theory]
    [InlineData("STARTED", false, "start")]
    [InlineData("BUSY", true, "start --arg again")]
    public async Task EndsTheSetupWithThePhone(string start, bool again, string call)
    {
        // Only the nightly version is on this phone.
        _computer.PhoneSteps["tech.mmarca.openwatch.nightly"] = new(["IDLE", "READING", "WAITING", "WRITING", "DONE"]);
        _computer.PhoneStart = start;

        await _computer.Engine.Phone.RunAsync(Phone, Emulator, Charge, again, _ => { }, Ct);

        Assert.Equal(FakeComputer.Answer, _computer.PhoneAnswer);
        Assert.Contains($"var REQUEST = '{Convert.ToBase64String(_computer.PhoneRequest)}';", _computer.Hooks[^1]);
        Assert.Contains(_computer.Calls, line => line.EndsWith($"content://tech.mmarca.openwatch.nightly.fitbit.setup --method {call}"));
    }

    [Theory]
    [InlineData("STARTED", "FAILED", "could not go on")]
    [InlineData("STARTED", "READING", "still at “READING”")]
    [InlineData("NO_TRACKER", "IDLE", "No tracker in the app")]
    [InlineData("SEVERAL", "IDLE", "more than one")]
    public async Task SaysWhereThePhoneStopped(string start, string step, string reason)
    {
        _computer.PhoneSteps["tech.mmarca.openwatch"] = new([step]);
        _computer.PhoneStart = start;

        var error = await Assert.ThrowsAsync<ExtractorException>(() => _computer.Engine.Phone.RunAsync(Phone, Emulator, Charge, false, _ => { }, Ct));

        Assert.Contains(reason, error.Message);
        // Nothing went to the vendor's servers.
        Assert.All(_computer.Hooks, hook => Assert.Contains("var DRY_RUN = true;", hook));
    }

    [Fact]
    public async Task SaysWhenNoAppOnThePhoneTakesPart() => Assert.Contains("No app on the phone",
        (await Assert.ThrowsAsync<ExtractorException>(() => _computer.Engine.Phone.RunAsync(Phone, Emulator, Charge, false, _ => { }, Ct))).Message);
}
