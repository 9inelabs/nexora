using Avalonia;
using Avalonia.Controls;
using NexAudio.App.Controls;
using NexAudio.App.Services;

namespace Nexora.Tests;

/// <summary>Change requests, phase 3: the desk's size steps, strip widths and fitting the window.</summary>
public class DisplaySizeTests
{
    private static UserPrefs Read(string json) => System.Text.Json.JsonSerializer.Deserialize<UserPrefs>(json)!.Clean();

    [Fact]
    public void A_new_engineer_starts_at_90_percent_with_normal_strips()
    {
        var p = new UserPrefs().Clean();
        Assert.Equal(0.9, p.TextScale);
        Assert.Equal("normal", p.Density);
        Assert.Equal(2, p.SizeVersion);
    }

    [Theory]
    [InlineData("""{"TextScale":1}""", 0.9)]        // the old "Normal" becomes the new usual size, so everything fits
    [InlineData("""{"TextScale":1.15}""", 1.15)]    // the old "Large" is kept
    [InlineData("""{"TextScale":1.3}""", 1.3)]
    [InlineData("""{"TextScale":1,"SizeVersion":2}""", 1.0)] // chosen 100 % on purpose: kept
    [InlineData("""{"TextScale":0.72,"SizeVersion":2}""", 0.7)]
    [InlineData("""{"TextScale":5,"SizeVersion":2}""", 1.3)]
    public void Sizes_saved_by_older_versions_move_to_the_new_steps(string json, double want) =>
        Assert.Equal(want, Read(json).TextScale);

    [Fact]
    public void Unknown_strip_widths_go_back_to_normal()
    {
        Assert.Equal("compact", Read("""{"Density":"compact"}""").Density);
        Assert.Equal("normal", Read("""{"Density":"huge"}""").Density);
    }

    [Theory]
    [InlineData(0.9, 1080, 0.9)]   // fits: drawn at the size chosen
    [InlineData(1.3, 1080, 1.2558)] // too big for the window: drawn just small enough to fit
    [InlineData(0.9, 700, 0.8140)]  // a small laptop screen: smaller still, so nothing overlaps
    [InlineData(1.0, 2000, 1.0)]
    public void The_desk_is_drawn_no_bigger_than_the_window_can_hold(double chosen, double height, double drawn)
    {
        var content = new Border();
        var box = new ScaleBox { Scale = chosen, FitHeight = 860, Child = content };
        box.Measure(new Size(1920, height));
        box.Arrange(new Rect(0, 0, 1920, height));
        Assert.Equal(drawn, box.Effective, 3);
        // The content is laid out in the room it has at that size, so it fills the window exactly.
        Assert.InRange(content.Bounds.Height, height / drawn - 1, height / drawn + 1);
        Assert.InRange(content.Bounds.Width, 1920 / drawn - 1, 1920 / drawn + 1);
    }
}
