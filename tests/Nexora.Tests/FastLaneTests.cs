using Nexora.Core.Speech;

namespace Nexora.Tests;

/// <summary>The fast listening lane: words arrive as they are spoken and references are offered as soon as they are settled.</summary>
public class FastLaneTests
{
    private sealed class Clock
    {
        public long Ms;
    }

    private static (FastLane Lane, List<string> Heard, Clock Clock) Make()
    {
        var clock = new Clock();
        var lane = new FastLane(() => clock.Ms);
        var heard = new List<string>();
        lane.Heard += (h, _) => heard.Add(h.Label);
        return (lane, heard, clock);
    }

    /// <summary>Feeds words the way the recogniser does: a little more every 300 ms, ticking in between.</summary>
    private static void Say(FastLane lane, Clock clock, params string[] growing)
    {
        foreach (var text in growing)
        {
            lane.Partial(text);
            for (var i = 0; i < 3; i++)
            {
                clock.Ms += 100;
                lane.Tick();
            }
        }
    }

    [Fact]
    public void WaitsForTheVerseBeforeOfferingTheChapter()
    {
        var (lane, heard, clock) = Make();
        Say(lane, clock, "turn to john", "turn to john chapter three", "turn to john chapter three verse", "turn to john chapter three verse sixteen");
        // Settles 400 ms after the words stop growing.
        for (var i = 0; i < 3; i++) { clock.Ms += 100; lane.Tick(); }
        Assert.Equal(["John 3:16"], heard);
    }

    [Fact]
    public void WaitsForTheSecondHalfOfANumber()
    {
        var (lane, heard, clock) = Make();
        Say(lane, clock, "romans eight", "romans eight twenty", "romans eight twenty eight");
        clock.Ms += 500;
        lane.Tick();
        Assert.Equal(["Romans 8:28"], heard);
    }

    [Fact]
    public void AReferenceInTheMiddleIsOfferedAtOnce()
    {
        var (lane, heard, clock) = Make();
        lane.Partial("john three sixteen says for god so loved");
        Assert.Equal(["John 3:16"], heard);
        Say(lane, clock, "john three sixteen says for god so loved the world");
        Assert.Single(heard);
    }

    [Fact]
    public void TheEndOfTheSentenceOffersWhatWasWaiting()
    {
        var (lane, heard, _) = Make();
        lane.Partial("let us read first corinthians thirteen");
        Assert.Empty(heard);
        lane.Final("let us read first corinthians thirteen");
        Assert.Equal(["1 Corinthians 13"], heard);
    }

    [Fact]
    public void CommandsCountAgainInTheNextSentence()
    {
        var (lane, heard, _) = Make();
        lane.Final("next verse");
        lane.Final("next verse");
        Assert.Equal(["Next verse", "Next verse"], heard);
    }

    [Theory]
    [InlineData("john chapter three vers sixteen", "John 3:16")]
    [InlineData("now look at romans chaps are eight first twenty eight", "Romans 8:28")]
    [InlineData("palm twenty three verse one the lord is my shepherd", "Psalms 23:1")]
    public void HearsThroughCommonMishearings(string text, string expected)
    {
        var (lane, heard, _) = Make();
        lane.Final(text);
        Assert.Equal([expected], heard);
    }
}
