using DuckOut.Cli;
using DuckOut.Core;
using DuckOut.Infrastructure;
using DuckOut.Tray;

namespace DuckOut.Tests;

public class DryRunTests
{
    private readonly FakeClock _clock = new();
    private readonly FakeMeetingControls _teams;
    private readonly ListLog _log = new();
    private readonly DryRunMeetingControls _dry;

    public DryRunTests()
    {
        _teams = new FakeMeetingControls(_clock);
        _dry = new DryRunMeetingControls(_teams, _log);
    }

    [Fact]
    public void Press_NeverReachesTeams_AndIsLogged()
    {
        var result = _dry.Press(Device.Mic, DeviceState.On);

        Assert.Equal(PressOutcome.Pressed, result.Outcome);
        Assert.Empty(_teams.Presses);
        Assert.Equal(DeviceState.On, _teams.State[Device.Mic]);
        Assert.Contains(_log.Lines, l => l.Contains("DRY RUN: would press the Mic button (On → Off)", StringComparison.Ordinal));
    }

    [Fact]
    public void Read_AfterAPress_ReportsTheSimulatedState()
    {
        _dry.Press(Device.Mic, DeviceState.On);

        var reading = _dry.Read(Device.Mic);
        Assert.Equal(DeviceState.Off, reading.State);
        Assert.Contains("dry run", reading.Detail);
        Assert.Equal(DeviceState.On, _dry.Read(Device.Camera).State); // untouched device reads real
    }

    [Fact]
    public void SecondPress_EndsTheSimulation()
    {
        _dry.Press(Device.Mic, DeviceState.On);
        _dry.Press(Device.Mic, DeviceState.Off);

        var reading = _dry.Read(Device.Mic);
        Assert.Equal(DeviceState.On, reading.State);
        Assert.DoesNotContain("dry run", reading.Detail);
    }

    [Fact]
    public void RealChange_DropsTheSimulation()
    {
        _dry.Press(Device.Mic, DeviceState.On);   // pretend muted
        _teams.State[Device.Mic] = DeviceState.Off; // you really muted in Teams

        Assert.Equal(DeviceState.Off, _dry.Read(Device.Mic).State);
        Assert.Contains(_log.Lines, l => l.Contains("really changed", StringComparison.Ordinal));

        _teams.State[Device.Mic] = DeviceState.On;  // and unmuted again: real state, no stale simulation
        Assert.Equal(DeviceState.On, _dry.Read(Device.Mic).State);
    }

    [Fact]
    public void MeetingGone_ClearsSimulations()
    {
        _dry.Press(Device.Mic, DeviceState.On);
        _teams.MeetingId = null;
        Assert.Null(_dry.FindMeeting());

        _teams.MeetingId = "meeting-2";
        Assert.Equal(DeviceState.On, _dry.Read(Device.Mic).State);
    }

    [Fact]
    public void WithTheCoordinator_TheWholeFlowRuns_ButNothingIsPressed()
    {
        var scheduler = new FakeScheduler(_clock);
        var notifier = new RecordingNotifier();
        var indicator = new RecordingIndicator();
        var sut = new HideCoordinator(_dry, _clock, scheduler, notifier, indicator, _log,
            new CoordinatorOptions(TimeSpan.FromSeconds(5), DeviceSelection.MicAndCamera, RepeatPressBehavior.Extend, TimeSpan.FromMilliseconds(1500)));

        sut.HotkeyPressed(_clock.NowMs);
        Assert.True(sut.IsHidden);
        Assert.True(indicator.IsShowingHidden);

        scheduler.RunNext();
        Assert.False(sut.IsHidden);

        Assert.Empty(_teams.Presses);
        Assert.Equal(DeviceState.On, _teams.State[Device.Mic]);
        Assert.Equal(DeviceState.On, _teams.State[Device.Camera]);
        Assert.Equal(4, _log.Lines.Count(l => l.Contains("DRY RUN: would press", StringComparison.Ordinal)));
        Assert.DoesNotContain(notifier.Messages, m => m.Level is "warning" or "error");
    }

    [Fact]
    public void CommandLine_DryRun_IsForTheTrayOnly()
    {
        var ok = CommandLine.Parse(["--dry-run"]);
        Assert.Equal(RunMode.Tray, ok.Mode);
        Assert.True(ok.DryRun);
        Assert.Null(ok.Error);

        var bad = CommandLine.Parse(["--status", "--dry-run"]);
        Assert.Equal(RunMode.Help, bad.Mode);
        Assert.Contains("tray app only", bad.Error);
    }

    [Fact]
    public void Overlay_SaysDryRun()
    {
        Assert.Equal("Dry run — 3", CountdownOverlay.FormatText(TimeSpan.FromSeconds(3), dryRun: true));
        Assert.Equal("Hidden — 3", CountdownOverlay.FormatText(TimeSpan.FromSeconds(3)));
    }
}

public class FileLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DuckOutLogTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void WritesLevelsAndExceptions_ToTodaysFile()
    {
        string file;
        using (var log = new FileLog(_dir))
        {
            file = log.CurrentFile;
            log.Info("hello");
            log.Warn("careful");
            log.Error("broken", new InvalidOperationException("boom"));
        } // Dispose drains the queue

        Assert.Equal($"duckout-{DateTime.Now:yyyyMMdd}.log", Path.GetFileName(file));
        string text = File.ReadAllText(file);
        Assert.Contains("INFO  [", text);
        Assert.Contains("] hello", text);
        Assert.Contains("WARN  [", text);
        Assert.Contains("ERROR [", text);
        Assert.Contains("System.InvalidOperationException: boom", text);
    }

    [Fact]
    public void PurgesFilesOlderThanTheRetention_AndKeepsRecentOnes()
    {
        Directory.CreateDirectory(_dir);
        string old = Path.Combine(_dir, "duckout-20200101.log");
        string recent = Path.Combine(_dir, "duckout-recent.log");
        string other = Path.Combine(_dir, "notes.txt");
        foreach (var f in new[] { old, recent, other })
        {
            File.WriteAllText(f, "x");
        }
        File.SetLastWriteTime(old, DateTime.Now.AddDays(-30));
        File.SetLastWriteTime(other, DateTime.Now.AddDays(-30));

        using (new FileLog(_dir, retainDays: 14))
        {
        }

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(other)); // only DuckOut's own log files are touched
    }

    [Fact]
    public void RollsOverAtTheSizeCap()
    {
        using (var log = new FileLog(_dir, maxFileBytes: 300))
        {
            for (int i = 0; i < 20; i++)
            {
                log.Info($"line {i:00} padding padding padding");
            }
        }

        var files = Directory.GetFiles(_dir, "duckout-*.log").Select(Path.GetFileName).Order().ToList();
        Assert.True(files.Count > 1, $"expected several files, got {string.Join(", ", files)}");
        Assert.Contains($"duckout-{DateTime.Now:yyyyMMdd}-1.log", files);
        string all = string.Concat(Directory.GetFiles(_dir).Order().Select(File.ReadAllText));
        for (int i = 0; i < 20; i++)
        {
            Assert.Contains($"line {i:00} ", all); // nothing lost
        }
    }
}
