using Nexora.Core.Model;
using Nexora.Core.Protocol;

namespace Nexora.Tests;

public class StageAndSlideTests
{
    [Fact]
    public void A_stage_box_stays_on_the_screen()
    {
        var b = new StageBox(StageBoxKind.Current, 0.9, -0.2, 0.5, 2, 9).Clamped();
        Assert.Equal(0.5, b.W);
        Assert.Equal(1, b.H);
        Assert.Equal(0.5, b.X, 6);
        Assert.Equal(0, b.Y);
        Assert.Equal(3, b.Scale);
        Assert.True(new StageBox(StageBoxKind.Clock, 0, 0, 0, 0).Clamped().W >= 0.04);
    }

    [Fact]
    public void Every_ready_made_stage_layout_fits_the_screen_and_shows_the_words()
    {
        Assert.NotEmpty(StagePresets.All);
        foreach (var (name, boxes) in StagePresets.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.Contains(boxes, b => b.Kind == StageBoxKind.Current);
            foreach (var b in boxes) Assert.Equal(b, b.Clamped());
        }
    }

    [Fact]
    public void The_classic_stage_layout_is_kept_when_there_are_no_boxes()
    {
        Assert.False(StageLayout.Default.Custom);
        Assert.False((StageLayout.Default with { Boxes = [] }).Custom);
        Assert.True((StageLayout.Default with { Boxes = StagePresets.All[0].Boxes }).Custom);
    }

    [Theory]
    [InlineData("Verse 1", "#6EA8FE")]
    [InlineData("V2", "#6EA8FE")]
    [InlineData("Chorus", "#E9C77E")]
    [InlineData("C", "#E9C77E")]
    [InlineData("Pre-Chorus", "#F0A36B")]
    [InlineData("Bridge", "#B48CF2")]
    [InlineData("Tag", "#7DD3A8")]
    [InlineData("Intro", "#9CA3AF")]
    [InlineData("Something else", "#C8CAD0")]
    public void Song_parts_get_their_group_colour(string label, string colour) => Assert.Equal(colour, SongGroups.Colour(label));

    [Fact]
    public void A_slide_text_box_stays_on_the_slide_and_keeps_sane_values()
    {
        var b = new SlideTextBox(new string('a', 900), 0.95, 0.95, 0.3, 0.3, 999, Align: "sideways").Clamped();
        Assert.Equal(600, b.Text.Length);
        Assert.Equal(0.7, b.X, 6);
        Assert.Equal(0.7, b.Y, 6);
        Assert.Equal(300, b.FontSize);
        Assert.Equal("center", b.Align);
        Assert.Equal("left", new SlideTextBox("x", 0, 0, 0.5, 0.5, Align: "left").Clamped().Align);
    }

    [Fact]
    public void A_designed_slide_and_a_custom_stage_go_over_the_wire()
    {
        var slide = new AnnouncementSlide("a1", "Picnic", "After service", "Sunday", null, false, 10, null,
            [new SlideTextBox("Church picnic", 0.1, 0.2, 0.8, 0.2, 96, "#E9C77E", true, "left")]);
        var back = (SaveAnnouncements)Wire.Deserialize(Wire.Serialize(new SaveAnnouncements([slide])))!;
        Assert.True(back.Slides[0].Designed);
        Assert.Equal(slide.Boxes![0], back.Slides[0].Boxes![0]);

        var stage = new SaveStage(StageLayout.Default with { Boxes = [new StageBox(StageBoxKind.Notes, 0.1, 0.1, 0.3, 0.2, 1.2, "Look at camera 2")] }, ["Point one"]);
        var s = (SaveStage)Wire.Deserialize(Wire.Serialize(stage))!;
        Assert.True(s.Layout.Custom);
        Assert.Equal("Look at camera 2", s.Layout.Boxes![0].Text);
        Assert.Equal(StageBoxKind.Notes, s.Layout.Boxes[0].Kind);
    }

    [Fact]
    public void Slides_and_stage_layouts_saved_before_the_editors_still_load()
    {
        var slide = System.Text.Json.JsonSerializer.Deserialize<AnnouncementSlide>(
            """{"id":"a1","title":"Picnic","details":"","dateText":"","imageId":null,"imageOnly":false,"seconds":8,"expires":null}""", Wire.Options)!;
        Assert.False(slide.Designed);
        var layout = System.Text.Json.JsonSerializer.Deserialize<StageLayout>("""{"clock":true,"next":false}""", Wire.Options)!;
        Assert.False(layout.Custom);
        Assert.False(layout.Next);
    }

    [Fact]
    public void A_ticker_message_keeps_its_place_over_the_wire()
    {
        var m = new SaveMessages([new MessageTemplate("m1", "Welcome", "Welcome to church", 0, MessagePlace.Ticker)]);
        var back = (SaveMessages)Wire.Deserialize(Wire.Serialize(m))!;
        Assert.Equal(MessagePlace.Ticker, back.Messages[0].Place);
    }
}
