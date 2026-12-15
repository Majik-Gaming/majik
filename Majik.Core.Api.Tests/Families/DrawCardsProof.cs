using System.Globalization;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The proof of <see cref="DrawCardsFamily"/> (#5969; line-shape proof design 4.5): an instant whose only instruction is the
/// reading's draw is cast, and draws nothing as it is cast; as it resolves its controller draws exactly the printed number of
/// cards, one at a time from the top of their own library, and no other seat changes (CR 121.1, 121.2, 109.5, 608.2c). The
/// card is the smallest frame that holds the reading: the spell the family's own definition form gives
/// (<see cref="DrawCardsFamily.DefineSpell"/>), so the proof plays what the generator writes.
/// </summary>
public sealed class DrawCardsProof : WholeLineProof<DrawCardsFamily>
{
    internal const string Fixture = "Draw Fixture";
    private const string Original = "original";

    public override string PartitionOf(LineReading node) => DrawCardsFamily.PartitionOf(node);

    // The instant whose own paragraph is the line: the render is read back from it.
    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Instant", Layout = "normal", ManaCost = "{0}", OracleText = Family.TryRender(node) ?? "",
    };

    public override void Arrange(LineReading node, Scene scene) => scene.Facts[Original] = node;

    internal static int CountOf(LineReading node) => int.Parse(node.Parameters, CultureInfo.InvariantCulture);

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var you = scene.You;
        var definition = CardDefinition.Instant(Fixture, "{0}");
        if (!omitLine) definition.Spell(_ => { }, Family.DefineSpell(node)!.Effect);
        var spell = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        // The expectation is the original reading's, whatever was played in its place.
        var cards = CountOf((LineReading)scene.Facts[Original]!);
        var top = you.Zones.Library.GetCards().Take(cards).ToList();
        var drawn = game.Record<CardDrawnEvent>();

        (await game.CastAsync(you, spell)).Should().BeTrue("the fixture instant is cast");
        drawn.Should().BeEmpty("nothing is drawn until the spell resolves (CR 608.2)");
        you.Zones.Hand.GetCards().Should().BeEmpty();
        await game.ResolveAsync();

        drawn.Select(d => d.Card).Should().Equal(top, "the top of the controller's own library, one card at a time (CR 121.1, 121.2)");
        drawn.Select(d => d.Player).Should().AllBeEquivalentTo(you);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var cards = CountOf(node);
        after[0].Hand.Should().Equal(ScenarioKit.Library.Take(cards));
        after[0].Library.Should().Be(before[0].Library - cards);
        after[0].Graveyard.Should().Contain(Fixture, "the spell is put into its owner's graveyard as it finishes (CR 608.2n)");
        ScenarioKit.Unchanged(before, after, Enumerable.Range(1, after.Seats.Count - 1).ToArray());
    }

    /// <summary>The count one card more and fewer, and the spellings the family does not read: each is a different line, or
    /// none, that the reading's own count does not pass.</summary>
    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        var cards = CountOf(node);
        yield return node with { Parameters = (cards == 5 ? 4 : cards + 1).ToString(CultureInfo.InvariantCulture) };
        yield return node with { Parameters = (cards == 1 ? 2 : cards - 1).ToString(CultureInfo.InvariantCulture) };
        yield return node with { Parameters = "0" };
        yield return node with { Parameters = "6" };
        yield return node with { Parameters = "0" + node.Parameters };
        yield return node with { Parameters = "one" };
    }
}
