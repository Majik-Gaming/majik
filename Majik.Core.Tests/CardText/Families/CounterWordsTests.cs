using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The one table of counter words (CR 122.1): what each row means, and what the source's own counters read and
/// print back as.</summary>
[Trait("NotAGuard", "unit tests of one table and its reader")]
public sealed class CounterWordsTests
{
    private static readonly CardEntity Artifact = new() { Name = "Fixture", TypeLine = "Artifact" };

    private static EffectDef.PutCounters? Read(string phrase, Referent referent = Referent.Source)
    {
        var session = Grammar.Engine.Start(Artifact);
        var node = session.Read<EffectDef.PutCounters>(NodeKind.Effect, new Phrase(phrase, Artifact, referent));
        if (node is not null) session.Render(NodeKind.Effect, node).Should().Be(phrase);
        return node;
    }

    // CR 122.1b: only a keyword counter gives the permanent a keyword; the engine's own judge agrees with the table.
    [Fact]
    public void EachRowMeansWhatTheEngineMakesOfIt()
    {
        foreach (var row in CounterWords.All)
        {
            (CounterRules.Keyword(row.Counter) is not null).Should().Be(row.Kind == CounterWordKind.Keyword, row.Word);
            PutCountersEffectFamily.IsKeyword(row.Counter).Should().Be(row.Kind == CounterWordKind.Keyword, row.Word);
            CounterRules.TryPowerToughness(row.Counter, out _, out _).Should().Be(row.Kind == CounterWordKind.Size, row.Word);
            row.Word.Should().Be(row.Counter.Name.ToLowerInvariant());
        }
    }

    [Fact]
    public void EveryMarkerIsReadForTheSourceAndPrintedBack_AndNotForATarget()
    {
        var markers = CounterWords.All.Where(row => row.Kind == CounterWordKind.Marker).ToArray();
        markers.Should().HaveCountGreaterThan(30);
        foreach (var row in markers)
        {
            var article = row.Word[0] is 'a' or 'e' or 'i' or 'o' or 'u' ? "an" : "a";
            Read($"put {article} {row.Word} counter on this artifact")!.Counter.Should().Be(row.Counter);
            Read($"put two {row.Word} counters on it")!.Counter.Should().Be(row.Counter);
            Read($"put {article} {row.Word} counter on target creature").Should().BeNull(row.Word);
            PutCountersEffectFamily.CounterOf(row.Word).Should().BeNull(row.Word);
        }
    }

    [Fact]
    public void TheSourceTakesAMinusCounter() =>
        Read("put a -1/-1 counter on this artifact")!.Counter.Should().Be(CounterType.MinusOneMinusOne);

    // A word outside the table is not read: keywords that count these counters, level and lore, counters with rules of
    // their own that have no games, player counters, and a keyword the engine does not run.
    [Theory]
    [InlineData("time")]
    [InlineData("fade")]
    [InlineData("age")]
    [InlineData("level")]
    [InlineData("lore")]
    [InlineData("loyalty")]
    [InlineData("defense")]
    [InlineData("poison")]
    [InlineData("experience")]
    [InlineData("shield")]
    [InlineData("finality")]
    [InlineData("exalted")]
    [InlineData("-0/-1")]
    public void AWordOutsideTheTableIsNotRead(string word)
    {
        var article = word[0] is 'a' or 'e' or 'i' or 'o' or 'u' ? "an" : "a";
        CounterWords.Of(word).Should().BeNull();
        Read($"put {article} {word} counter on this artifact").Should().BeNull();
    }

    // A cost reads the same words. A stun counter is not spent: the rules give it its own use.
    [Fact]
    public void ACostSpendsAMarker_NotAStunCounter()
    {
        static CostDef.RemoveCounters? Cost(string phrase) =>
            Grammar.Engine.Start(Artifact).Read<CostDef.RemoveCounters>(NodeKind.Cost, new Phrase(phrase, Artifact));

        Cost("Remove a page counter from this artifact")!.Counter.Should().Be(CounterType.Page);
        Cost("Remove a stun counter from this artifact").Should().BeNull();
    }

    // CR 201.5, 603.2: "it" is the source only where the trigger names the source.
    [Theory]
    [InlineData("put a charge counter on it", Referent.TriggeringPermanent)]
    [InlineData("put a charge counter on it", Referent.None)]
    [InlineData("put a flying counter on this artifact", Referent.Source)]
    [InlineData("put a stun counter on this artifact", Referent.Source)]
    [InlineData("put a charge counter on another artifact", Referent.Source)]
    [InlineData("put a charge counter on this artifact and draw a card", Referent.Source)]
    public void ANearMissIsNotRead(string phrase, Referent referent) => Read(phrase, referent).Should().BeNull();
}
