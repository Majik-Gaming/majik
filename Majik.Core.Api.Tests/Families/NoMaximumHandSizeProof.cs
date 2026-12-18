using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The reading in one game of two turns: with the permanent in play its controller holds nine cards through the
/// cleanup step (CR 402.2, 514.1) and the other seat, with nine, discards two; without the line the controller
/// discards two as well.
/// </summary>
public sealed class NoMaximumHandSizeProof : WholeLineProof<NoMaximumHandSizeFamily>
{
    private const string Fixture = "Hand Fixture";
    private const string Yours = "yours";
    private const string Theirs = "theirs";

    public override string PartitionOf(LineReading node) => NoMaximumHandSizeFamily.PartitionOf(node);

    protected override CardEntity Host(LineReading node) => new()
    {
        Name = Fixture, TypeLine = "Artifact", ManaCost = "{1}", OracleText = Family.TryRender(node),
    };

    public override void Arrange(LineReading node, Scene scene)
    {
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var definition = CardDefinition.Artifact(Fixture, "{1}");
        if (!omitLine)
            foreach (var ability in Family.Define(node)!.Value)
                definition.WithAbility(ability);
        scene.Facts[Fixture] = scene.Game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You));
        scene.Facts[Yours] = await NoMaximumHandSizeGames.CleanupOf(scene.Game, scene.You, turn: 2);
        scene.Facts[Theirs] = await NoMaximumHandSizeGames.CleanupOf(scene.Game, scene.Game.Bob, turn: 3);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        scene.Facts[Yours].Should().Be(new Cleanup(Discarded: 0, Kept: 9), "its controller has no maximum hand size");
        scene.Facts[Theirs].Should().Be(new Cleanup(Discarded: 2, Kept: 7), "the other seat has the usual seven");
        // The line is the one static ability and nothing else: an ability the reading adds beside it is as wrong as one it lacks.
        ((ICard)scene.Facts[Fixture]!).Abilities.Should().ContainSingle("the reading is one ability (CR 113.3d)")
            .Which.Should().BeOfType<NoMaximumHandSizeAbility>();
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = "players" };
        yield return node with { Parameters = "" };
    }
}

/// <summary>What a seat's own turn did to its hand at the cleanup step.</summary>
internal readonly record struct Cleanup(int Discarded, int Kept);

internal static class NoMaximumHandSizeGames
{
    /// <summary>One turn of <paramref name="player"/>, who holds nine cards at its cleanup step (the turn draws one).</summary>
    public static async Task<Cleanup> CleanupOf(TestGame game, Player player, int turn)
    {
        for (var i = 0; i < 8; i++) game.Place(player, "Plains", Zones.ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();
        var before = discards.Count;
        await game.RunTurnAsync(player, turn);
        var discarded = discards.Skip(before).Count(e => ReferenceEquals(e.Player, player));
        return new Cleanup(discarded, player.Zones.Hand.Count);
    }
}
