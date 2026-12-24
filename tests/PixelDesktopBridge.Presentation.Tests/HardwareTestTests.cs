using System.ComponentModel;
using PixelDesktopBridge.Core.Acceptance;
using PixelDesktopBridge.Core.Tests.Fakes;
using Xunit;

namespace PixelDesktopBridge.Presentation.Tests;

public sealed class HardwareTestTests : AppTest
{
    private HardwareTestViewModel Test => App.Diagnostics.HardwareTest;

    [Fact]
    public async Task The_person_is_led_through_the_test()
    {
        await Ui;
        await PrepareAsync();
        Test.PropertyChanged += Help;

        await Test.StartCommand.ExecuteAsync(null);

        Assert.Equal("The test is complete", Test.Title);
        Assert.StartsWith("10 of 10 passed.", Test.Text, StringComparison.Ordinal);
        Assert.All(Test.Results, r => Assert.Equal(("passed", Tone.Good), (r.Outcome, r.Tone)));
        Assert.True(Platform.WindowShown > 5);
        await UntilTitleAsync("Pixel 9 Pro XL is ready");

        Platform.File = Path.Combine(Folder, "result.txt");
        await Test.SaveCommand.ExecuteAsync(null);
        string report = await File.ReadAllTextAsync(Platform.File, Token);
        Assert.Contains("Pixel 9 Pro XL (komodo)", report);
        Assert.Contains("- PixelDesktopBridge: 1.2.3", report);
        Assert.Contains("| E | The phone's screen can be switched off completely | passed |", report);
        Assert.DoesNotContain(FakePhone.Serial, report);
    }

    [Fact]
    public async Task Stopping_keeps_what_was_found_out()
    {
        await Ui;
        await PrepareAsync();
        Task run = Test.StartCommand.ExecuteAsync(null);
        await UntilAsync(() => Test.IsAsking, "Expected a question.");
        Assert.Equal(("Look at the desktop window", "Yes", "No"), (Test.Title, Test.Yes, Test.No));
        Assert.False(Test.IsWorking);
        Assert.False(Test.StartCommand.CanExecute(null));

        Test.CancelCommand.Execute(null);
        await run;

        Assert.Equal("The test was stopped", Test.Title);
        Assert.StartsWith("2 of 10 passed.", Test.Text, StringComparison.Ordinal);
        Assert.Equal("not tested", Test.Results.Single(r => r.Id == "C").Outcome);
        Assert.True(Test.SaveCommand.CanExecute(null));
        Assert.False(Test.AnswerYesCommand.CanExecute(null));
        await UntilTitleAsync("Pixel 9 Pro XL is ready");
    }

    [Fact]
    public async Task Closing_the_application_ends_the_test()
    {
        await Ui;
        await PrepareAsync();
        Task run = Test.StartCommand.ExecuteAsync(null);
        await UntilAsync(() => Test.IsAsking, "Expected a question.");

        await App.DisposeAsync();
        await run;

        Assert.False(Test.IsRunning);
        Assert.False(Phone.IsPanelOff);
    }

    [Fact]
    public async Task There_is_nothing_to_test_without_a_phone()
    {
        await Ui;
        App.Start();
        await UntilTitleAsync("Connect your Pixel");

        Assert.False(Test.StartCommand.CanExecute(null));
        Assert.False(Test.SaveCommand.CanExecute(null));
        Assert.Empty(Test.Results);
        Assert.Empty(Test.Title);
    }

    private async Task PrepareAsync()
    {
        await ConnectAsync();
        Test.Timings = new AcceptanceTimings
        {
            Start = TimeSpan.FromSeconds(8),
            Reaction = TimeSpan.FromSeconds(2),
            Settle = TimeSpan.FromMilliseconds(100),
            Dark = TimeSpan.FromMilliseconds(200),
            Sample = TimeSpan.FromMilliseconds(50),
            Cable = TimeSpan.FromSeconds(6),
        };
    }

    /// <summary>Does what the window says, like a person.</summary>
    private void Help(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Test.IsAsking) && Test.IsAsking)
        {
            if (Test.Title == "Move a window")
            {
                Phone.Drag("com.android.settings", 40, 30);
            }
            else if (Test.Title == "Type something")
            {
                Phone.Typed = "lazy-42";
            }

            Platform.Post(() => Test.AnswerYesCommand.Execute(null));
        }
        else if (e.PropertyName == nameof(Test.Title) && Test.Title == "Pull the USB cable now")
        {
            _ = Phone.UnplugAsync();
        }
        else if (e.PropertyName == nameof(Test.Title) && Test.Title == "Plug the cable in again")
        {
            _ = Phone.PlugInAsync();
        }
    }
}
