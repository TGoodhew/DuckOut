using DuckOut.Core;

namespace DuckOut.Tests;

public class HideCoordinatorTests
{
    private readonly FakeClock _clock = new();
    private readonly FakeScheduler _scheduler;
    private readonly FakeMeetingControls _teams;
    private readonly RecordingNotifier _notifier = new();
    private readonly RecordingIndicator _indicator = new();
    private readonly ListLog _log = new();
    private readonly HideCoordinator _sut;

    public HideCoordinatorTests()
    {
        _scheduler = new FakeScheduler(_clock);
        _teams = new FakeMeetingControls(_clock);
        _sut = new HideCoordinator(_teams, _clock, _scheduler, _notifier, _indicator, _log, Options());
    }

    private static CoordinatorOptions Options(
        DeviceSelection devices = DeviceSelection.MicAndCamera,
        RepeatPressBehavior repeat = RepeatPressBehavior.Extend) =>
        new(TimeSpan.FromSeconds(5), devices, repeat, TimeSpan.FromMilliseconds(1500));

    private void Press() => _sut.HotkeyPressed(_clock.NowMs);

    private DeviceState Mic => _teams.State[Device.Mic];
    private DeviceState Camera => _teams.State[Device.Camera];

    // ---- hide → restore ----

    [Fact]
    public void Hide_TurnsOffBoth_ThenRestoresBothAfterTheCountdown()
    {
        Press();

        Assert.Equal(DeviceState.Off, Mic);
        Assert.Equal(DeviceState.Off, Camera);
        Assert.True(_sut.IsHidden);
        Assert.Equal([Device.Mic, Device.Camera], _sut.HiddenDevices);
        Assert.Equal(_clock.NowMs + 5000, _scheduler.NextDueMs);
        Assert.True(_indicator.IsShowingHidden);
        Assert.All(_teams.Presses, p => Assert.Equal(DeviceState.On, p.ExpectedBefore));

        Assert.True(_scheduler.RunNext());

        Assert.Equal(DeviceState.On, Mic);
        Assert.Equal(DeviceState.On, Camera);
        Assert.False(_sut.IsHidden);
        Assert.False(_indicator.IsShowingHidden);
        Assert.Equal(4, _teams.Presses.Count);
        Assert.DoesNotContain(_notifier.Messages, m => m.Level != "info");
    }

    [Fact]
    public void Hide_PressesBothBeforeConfirmingEither()
    {
        _teams.EffectDelayMs = 60;
        var order = new List<string>();
        _teams.AfterRead = d => order.Add($"read {d} ({_teams.Presses.Count} presses)");

        Press();

        // Two initial reads, then both presses, then the confirmation polling.
        Assert.Equal("read Mic (0 presses)", order[0]);
        Assert.Equal("read Camera (0 presses)", order[1]);
        Assert.Equal("read Mic (2 presses)", order[2]);
        Assert.True(_sut.IsHidden);
    }

    [Fact]
    public void Hide_WaitsForSlowConfirmation()
    {
        _teams.EffectDelayMs = 700; // e.g. the camera taking a moment
        Press();

        Assert.Equal(DeviceState.Off, Mic);
        Assert.Equal(DeviceState.Off, Camera);
        Assert.Empty(_notifier.Of("warning"));
    }

    [Fact]
    public void Hide_TouchesOnlyWhatIsOn_AndRestoresOnlyWhatItTurnedOff()
    {
        _teams.State[Device.Mic] = DeviceState.Off; // already muted

        Press();
        Assert.Equal(0, _teams.PressCount(Device.Mic));
        Assert.Equal(DeviceState.Off, Camera);
        Assert.Equal([Device.Camera], _sut.HiddenDevices);

        _scheduler.RunNext();
        Assert.Equal(DeviceState.Off, Mic); // never unmuted
        Assert.Equal(DeviceState.On, Camera);
        Assert.Equal(0, _teams.PressCount(Device.Mic));
    }

    [Fact]
    public void Hide_WhenEverythingIsAlreadyOff_DoesNothingAndSaysSo()
    {
        _teams.State[Device.Mic] = DeviceState.Off;
        _teams.State[Device.Camera] = DeviceState.Off;

        Press();

        Assert.Empty(_teams.Presses);
        Assert.False(_sut.IsHidden);
        Assert.Equal(0, _scheduler.Pending);
        Assert.Contains(_notifier.Of("info"), m => m.Title == "Nothing to hide");
    }

    // ---- unknown state: never toggle blind ----

    [Fact]
    public void UnknownState_LeavesThatDeviceAlone_AndWarns()
    {
        _teams.Unreadable.Add(Device.Mic);

        Press();

        Assert.Equal(0, _teams.PressCount(Device.Mic));
        Assert.Equal(DeviceState.On, Mic);
        Assert.Equal(DeviceState.Off, Camera); // the readable one still hides
        Assert.True(_sut.IsHidden);
        var warning = Assert.Single(_notifier.Of("warning"));
        Assert.Contains("Couldn't read your mic", warning.Message);
    }

    [Fact]
    public void UnknownState_ForBoth_DoesNothing()
    {
        _teams.Unreadable.Add(Device.Mic);
        _teams.Unreadable.Add(Device.Camera);

        Press();

        Assert.Empty(_teams.Presses);
        Assert.False(_sut.IsHidden);
        Assert.Equal(0, _scheduler.Pending);
        var warning = Assert.Single(_notifier.Of("warning"));
        Assert.Contains("mic", warning.Message);
        Assert.Contains("camera", warning.Message);
        Assert.DoesNotContain(_notifier.Messages, m => m.Title == "Nothing to hide");
    }

    [Fact]
    public void AlreadyMuted_IsNeverUnmuted_EvenWhenTheCameraIsUnreadable()
    {
        // The failure DuckOut exists to avoid: a muted user gets unmuted.
        _teams.State[Device.Mic] = DeviceState.Off;
        _teams.Unreadable.Add(Device.Camera);

        Press();
        _scheduler.RunNext();

        Assert.Empty(_teams.Presses);
        Assert.Equal(DeviceState.Off, Mic);
    }

    // ---- during the countdown ----

    [Fact]
    public void ManualUnmuteDuringCountdown_IsLeftAlone()
    {
        Press();
        _teams.State[Device.Mic] = DeviceState.On; // user unmuted in Teams

        _scheduler.RunNext();

        Assert.Equal(1, _teams.PressCount(Device.Mic)); // only the hide press
        Assert.Equal(DeviceState.On, Mic);
        Assert.Equal(DeviceState.On, Camera); // camera still restored
        Assert.Empty(_notifier.Of("error"));
    }

    [Fact]
    public void MeetingEndedDuringCountdown_CancelsQuietly()
    {
        Press();
        _teams.MeetingId = null;

        _scheduler.RunNext();

        Assert.Equal(2, _teams.Presses.Count); // no restore presses
        Assert.False(_sut.IsHidden);
        Assert.False(_indicator.IsShowingHidden);
        Assert.Empty(_notifier.Of("warning"));
        Assert.Empty(_notifier.Of("error"));
    }

    [Fact]
    public void DifferentMeetingAtRestoreTime_CancelsQuietly()
    {
        Press();
        _teams.MeetingId = "meeting-2";
        _teams.State[Device.Mic] = DeviceState.Off;

        _scheduler.RunNext();

        Assert.Equal(2, _teams.Presses.Count);
        Assert.Equal(DeviceState.Off, Mic);
        Assert.Empty(_notifier.Of("error"));
    }

    [Fact]
    public void MeetingEndsWhileRestoring_StopsQuietly()
    {
        Press();
        _teams.AfterRead = d =>
        {
            if (d == Device.Mic && _teams.Presses.Count == 2)
            {
                _teams.MeetingId = null; // ends right after the first restore read
            }
        };

        _scheduler.RunNext();

        Assert.Empty(_notifier.Of("error"));
        Assert.False(_sut.IsHidden);
    }

    // ---- pressing again while hidden ----

    [Fact]
    public void RepeatPress_Extend_RestartsTheCountdown()
    {
        Press();
        _clock.NowMs += 3000;
        Press();

        Assert.Equal(1, _scheduler.Pending);
        Assert.Equal(_clock.NowMs + 5000, _scheduler.NextDueMs);
        Assert.True(_sut.IsHidden);
        Assert.Equal(2, _teams.Presses.Count); // no extra presses

        _scheduler.RunNext();
        Assert.Equal(DeviceState.On, Mic);
        Assert.Equal(DeviceState.On, Camera);
    }

    [Fact]
    public void RepeatPress_Extend_IgnoresTheStaleTimerIfItAlreadyFired()
    {
        Press();
        Press(); // extend: first timer cancelled, but suppose its callback was already queued
        _scheduler.RunIncludingCancelled();

        // The stale callback did nothing; the live one restored exactly once.
        Assert.Equal(DeviceState.On, Mic);
        Assert.Equal(4, _teams.Presses.Count);
    }

    [Fact]
    public void RepeatPress_RestoreNow_RestoresImmediately()
    {
        _sut.Options = Options(repeat: RepeatPressBehavior.RestoreNow);
        Press();
        Press();

        Assert.False(_sut.IsHidden);
        Assert.Equal(DeviceState.On, Mic);
        Assert.Equal(DeviceState.On, Camera);
        Assert.Equal(0, _scheduler.Pending);
        _scheduler.RunIncludingCancelled(); // the cancelled countdown must not act
        Assert.Equal(4, _teams.Presses.Count);
    }

    [Fact]
    public void RepeatPress_Ignore_DoesNothing()
    {
        _sut.Options = Options(repeat: RepeatPressBehavior.Ignore);
        Press();
        long due = _scheduler.NextDueMs!.Value;
        _clock.NowMs += 2000;
        Press();

        Assert.True(_sut.IsHidden);
        Assert.Equal(due, _scheduler.NextDueMs);
        Assert.Equal(2, _teams.Presses.Count);
    }

    [Fact]
    public void CanHideAgainAfterRestoring()
    {
        Press();
        _scheduler.RunNext();
        Press();

        Assert.True(_sut.IsHidden);
        Assert.Equal(DeviceState.Off, Mic);
        Assert.Equal(6, _teams.Presses.Count);
    }

    // ---- no meeting ----

    [Fact]
    public void NoMeeting_ShowsBalloonAndDoesNothing()
    {
        _teams.MeetingId = null;
        Press();

        Assert.Empty(_teams.Presses);
        Assert.False(_sut.IsHidden);
        Assert.Contains(_notifier.Of("info"), m => m.Title == "No Teams meeting found");
    }

    // ---- failures ----

    [Fact]
    public void PressFailsOnHide_WarnsAndDoesNotTrackIt()
    {
        _teams.PressFails.Add(Device.Camera);
        Press();

        Assert.Equal([Device.Mic], _sut.HiddenDevices);
        Assert.Contains("Couldn't turn your camera off", Assert.Single(_notifier.Of("warning")).Message);
    }

    [Fact]
    public void PressUnconfirmedOnHide_WarnsButStillTracksIt_SoItCanBeRestored()
    {
        _teams.EffectDelayMs = 2000; // longer than the 1500 ms confirm timeout
        Press();

        Assert.Equal([Device.Mic, Device.Camera], _sut.HiddenDevices);
        Assert.Contains(_notifier.Of("warning"), m => m.Message.Contains("couldn't confirm", StringComparison.Ordinal));

        _teams.EffectDelayMs = 0;
        _scheduler.RunNext(); // by now the delayed change has landed: both read Off
        Assert.Equal(DeviceState.On, Mic);
        Assert.Equal(DeviceState.On, Camera);
    }

    [Fact]
    public void RestorePressFails_RaisesAnError()
    {
        Press();
        _teams.PressFails.Add(Device.Mic);

        _scheduler.RunNext();

        var error = Assert.Single(_notifier.Of("error"));
        Assert.Equal("Check Teams: restore failed", error.Title);
        Assert.Contains("mic", error.Message);
        Assert.Contains("MUTED", error.Message);
        Assert.Equal(DeviceState.On, Camera); // the other device still restored
    }

    [Fact]
    public void RestoreUnconfirmed_RaisesAnError()
    {
        Press();
        _teams.PressHasNoEffect.Add(Device.Camera);

        _scheduler.RunNext();

        var error = Assert.Single(_notifier.Of("error"));
        Assert.Contains("camera", error.Message);
        Assert.Contains("OFF", error.Message);
    }

    [Fact]
    public void RestoreStateUnreadable_RaisesAnError_AndDoesNotPress()
    {
        Press();
        _teams.Unreadable.Add(Device.Mic);

        _scheduler.RunNext();

        Assert.Equal(1, _teams.PressCount(Device.Mic));
        Assert.Contains("Couldn't check your mic", Assert.Single(_notifier.Of("error")).Message);
    }

    // ---- device selection, exit, watch ----

    [Fact]
    public void MicOnly_LeavesTheCameraAlone()
    {
        _sut.Options = Options(devices: DeviceSelection.MicOnly);
        Press();

        Assert.Equal(DeviceState.Off, Mic);
        Assert.Equal(DeviceState.On, Camera);
        Assert.Equal(0, _teams.PressCount(Device.Camera));
    }

    [Fact]
    public void CameraOnly_LeavesTheMicAlone()
    {
        _sut.Options = Options(devices: DeviceSelection.CameraOnly);
        Press();

        Assert.Equal(DeviceState.On, Mic);
        Assert.Equal(DeviceState.Off, Camera);
    }

    [Fact]
    public void RestoreOnExit_RestoresAndCancelsTheCountdown()
    {
        Press();
        _sut.Restore("DuckOut is exiting");

        Assert.Equal(DeviceState.On, Mic);
        Assert.Equal(DeviceState.On, Camera);
        _scheduler.RunIncludingCancelled();
        Assert.Equal(4, _teams.Presses.Count);
    }

    [Fact]
    public void Restore_WhenNotHidden_DoesNothing()
    {
        _sut.Restore("DuckOut is exiting");
        Assert.Empty(_teams.Presses);
        Assert.Equal(0, _teams.OperationsStarted);
    }

    [Fact]
    public void EveryOperation_IsBracketedForFocusRestore()
    {
        Press();
        _scheduler.RunNext();
        Assert.Equal(2, _teams.OperationsStarted);
        Assert.Equal(2, _teams.OperationsFinished);
    }

    [Fact]
    public void Watch_NeverPresses_AndLogsOnlyChanges()
    {
        _sut.Watch();
        _sut.Watch();
        _teams.State[Device.Mic] = DeviceState.Off;
        _sut.Watch();

        Assert.Empty(_teams.Presses);
        Assert.Equal(2, _log.Lines.Count(l => l.Contains("Watch:", StringComparison.Ordinal)));
    }
}
