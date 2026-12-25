using PixelDesktopBridge.Core.Acceptance;
using PixelDesktopBridge.Core.Diagnostics;
using PixelDesktopBridge.Core.Hosting;
using PixelDesktopBridge.Core.Phone;
using PixelDesktopBridge.Core.Session;
using PixelDesktopBridge.Core.Tests.Fakes;
using PixelDesktopBridge.Core.Tests.Hosting;
using Xunit;

namespace PixelDesktopBridge.Core.Tests.Acceptance;

public sealed class AcceptanceTestTests : BridgeTest
{
    private static readonly AcceptanceTimings _fast = new()
    {
        Start = TimeSpan.FromSeconds(8),
        Reaction = TimeSpan.FromMilliseconds(800),
        Settle = TimeSpan.FromMilliseconds(150),
        Dark = TimeSpan.FromMilliseconds(300),
        Sample = TimeSpan.FromMilliseconds(50),
        Cable = TimeSpan.FromSeconds(6),
    };

    [Fact]
    public async Task Every_promise_is_checked()
    {
        AcceptanceTest test = await CreateAsync(new Person(Phone));

        await test.RunAsync(Token);

        Assert.Equal("ABCDEFGHIJ", string.Concat(test.Results.Select(r => r.Id)));
        Assert.All(test.Results, r => Assert.Equal((r.Id, AcceptanceOutcome.Passed), (r.Id, r.Outcome)));
        Assert.All(test.Results, r => Assert.NotEmpty(r.Evidence));
        Assert.Contains("Pixel 9 Pro XL (komodo), Android 17", EvidenceOf(test, "A"));
        Assert.Contains("windowing mode freeform, desk 102", EvidenceOf(test, "B"));
        Assert.Contains("com.google.android.documentsui moved from 10,20 to 160,120", EvidenceOf(test, "C"));
        Assert.Contains("show “lazy-42”: 1", EvidenceOf(test, "D"));
        Assert.Contains("the phone's screen as Off", EvidenceOf(test, "E"));
        Assert.Contains("while the screen was off, com.android.settings moved", EvidenceOf(test, "F"));
        Assert.Contains("the phone's screen as On", EvidenceOf(test, "G"));
        Assert.Contains("the session is Reconnecting", EvidenceOf(test, "H"));
        Assert.Contains("after closing the desktop: screen On, displays: 1", EvidenceOf(test, "H"));
        Assert.Contains("as user 2000", EvidenceOf(test, "I"));
        Assert.Null(Bridge.Session);
        Assert.False(Phone.IsPanelOff);

        string report = AcceptanceReport.Create(test.Results, Bridge.State.Phone?.Details, "1.2.3", Redactor);
        Assert.Contains("| H | Pulling the cable ends everything safely | passed |", report);
        Assert.DoesNotContain(FakePhone.Serial, report);
    }

    [Fact]
    public async Task A_screen_that_does_not_go_off_is_not_hidden()
    {
        Phone.RefusesPanelOff = true;
        AcceptanceTest test = await CreateAsync(new Person(Phone) { LeavesCableIn = true });

        await test.RunAsync(Token);

        Assert.Equal(AcceptanceOutcome.Failed, OutcomeOf(test, "E"));
        Assert.Contains("the phone's screen as On", EvidenceOf(test, "E"));
        Assert.Equal([AcceptanceOutcome.Open, AcceptanceOutcome.Open, AcceptanceOutcome.Open], [OutcomeOf(test, "F"), OutcomeOf(test, "G"), OutcomeOf(test, "H")]);
    }

    [Fact]
    public async Task A_window_that_Android_has_moved_was_not_moved_by_the_person()
    {
        Phone.ArrangesWindowsLate = true;
        AcceptanceTest test = await CreateAsync(new Person(Phone) { Drags = false });

        await test.RunAsync(Token);

        Assert.Equal(AcceptanceOutcome.Failed, OutcomeOf(test, "C"));
        Assert.Contains("no window has moved", EvidenceOf(test, "C"));
    }

    [Fact]
    public async Task What_the_person_sees_counts_more_than_what_was_measured()
    {
        AcceptanceTest test = await CreateAsync(new Person(Phone) { Denies = ["Is its screen completely black?", "Did its screen come on again by itself, and does the phone work as usual?"] });

        await test.RunAsync(Token);

        Assert.Equal(AcceptanceOutcome.Failed, OutcomeOf(test, "E"));
        Assert.Equal(AcceptanceOutcome.Failed, OutcomeOf(test, "H"));
        Assert.Contains("Is its screen completely black?” Answer: No.", EvidenceOf(test, "E"));
    }

    [Fact]
    public async Task Without_a_desktop_the_rest_stays_open()
    {
        Phone.MakesDesktops = false;
        AcceptanceTest test = await CreateAsync(new Person(Phone));

        await test.RunAsync(Token);

        Assert.Equal(AcceptanceOutcome.Failed, OutcomeOf(test, "B"));
        Assert.All("CDEFGH", id => Assert.Equal(AcceptanceOutcome.Open, OutcomeOf(test, id.ToString())));
        Assert.Equal(AcceptanceOutcome.Passed, OutcomeOf(test, "I"));
    }

    [Fact]
    public async Task Another_phone_proves_nothing_about_the_Pixel_9_Pro_XL()
    {
        Phone.DeviceCode = "husky";
        AcceptanceTest test = await CreateAsync(new Person(Phone) { Denies = ["Do you see Android's desktop in it, with a taskbar at the bottom?"] });

        await test.RunAsync(Token);

        Assert.Equal(AcceptanceOutcome.Open, OutcomeOf(test, "A"));
    }

    [Fact]
    public async Task Words_that_never_arrive_fail_the_keyboard()
    {
        AcceptanceTest test = await CreateAsync(new Person(Phone) { TypesOnAnotherLayout = true, LeavesCableIn = true });

        await test.RunAsync(Token);

        Assert.Equal(AcceptanceOutcome.Failed, OutcomeOf(test, "D"));
    }

    [Fact]
    public async Task Cancelling_restores_the_phone()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        AcceptanceTest test = await CreateAsync(new Person(Phone) { OnQuestion = q => { if (q.Title == "Look at the phone") { cancellation.Cancel(); } } });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.RunAsync(cancellation.Token));

        Assert.Null(Bridge.Session);
        Assert.False(Phone.IsPanelOff);
        Assert.Equal((AcceptanceOutcome.Passed, AcceptanceOutcome.Open), (OutcomeOf(test, "B"), OutcomeOf(test, "E")));
    }

    [Fact]
    public async Task Words_are_not_taken_for_commands()
    {
        var shell = new PhoneShell(new(1));

        await Assert.ThrowsAsync<ArgumentException>(() => shell.CountOnScreenAsync("x", "a'; reboot '", Token));
    }

    private static string EvidenceOf(AcceptanceTest test, string id) => string.Join('\n', test.Results.Single(r => r.Id == id).Evidence);

    private static AcceptanceOutcome OutcomeOf(AcceptanceTest test, string id) => test.Results.Single(r => r.Id == id).Outcome;

    private async Task<AcceptanceTest> CreateAsync(Person person)
    {
        await Phone.PlugInAsync();
        Bridge.Start();
        await UntilAsync(BridgeStage.Ready);
        return new AcceptanceTest(Bridge, FakeShell, person) { Timings = person.LeavesCableIn ? _fast with { Cable = TimeSpan.FromMilliseconds(200) } : _fast };
    }

    /// <summary>Does what the test says.</summary>
    private sealed class Person(FakePhone phone) : IAcceptanceGuide
    {
        public string[] Denies { get; init; } = [];

        public bool LeavesCableIn { get; init; }

        public bool Drags { get; init; } = true;

        public bool TypesOnAnotherLayout { get; init; }

        public Action<AcceptanceQuestion>? OnQuestion { get; init; }

        public Task<bool> AskAsync(AcceptanceQuestion question, CancellationToken cancellationToken)
        {
            OnQuestion?.Invoke(question);
            cancellationToken.ThrowIfCancellationRequested();
            switch (question.Title)
            {
                case "Move a window" when Drags:
                    phone.Drag("com.google.android.documentsui", 150, 100);
                    break;
                case "Type something":
                    phone.Typed = TypesOnAnotherLayout ? "layz-42" : "lazy-42";
                    break;
                default:
                    break;
            }

            return Task.FromResult(!Denies.Contains(question.Text));
        }

        public void Tell(string title, string text)
        {
            switch (title)
            {
                case "The phone's screen stays off":
                    phone.Drag("com.android.settings", 5, 5);
                    break;
                case "Pull the USB cable now" when !LeavesCableIn:
                    _ = phone.UnplugAsync();
                    break;
                case "Plug the cable in again":
                    _ = phone.PlugInAsync();
                    break;
                default:
                    break;
            }
        }
    }
}
