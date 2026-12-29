using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>CR 118.9 — a cast that names the card it exiles keeps naming that card, and no other, when the search moves
/// it between copies of the game.</summary>
public class NamedPitchCastRebindTests
{
    [Fact]
    public async Task TheNamedCardIsTheOneExiled_OnTheCopyAndBack()
    {
        using var game = new TestGame();
        var force = game.Place(game.Alice, "Force of Will", ZoneType.Hand);
        game.Place(game.Alice, "Opt", ZoneType.Hand);
        game.Place(game.Alice, "Force of Negation", ZoneType.Hand);
        var theirs = game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.SetTurn(game.Bob);
        var context = game.Context(game.Alice);
        // The search keeps one card to give up: the cheapest (#3673).
        var pitch = LegalActionEnumerator.ForPriority(context, game.Alice).OfType<PriorityAction.CastSpell>()
            .Single(c => c.Card == force && c.AlternativeCost is PrintedAlternativeCost);
        var named = ((PrintedAlternativeCost)pitch.AlternativeCost!).NamedCard!;
        named.Name.Should().Be("Opt");

        var copy = GameStateCloner.Clone(context.AllPlayers, context.Stack);
        var cloned = CastCostRemap.Rebind(pitch, copy.CardMap[force.InstanceId], copy.PlayerMap[game.Alice], [], copy.Players);
        cloned.Should().NotBeNull();
        ((PrintedAlternativeCost)cloned!.AlternativeCost!).NamedCard.Should().BeSameAs(copy.CardMap[named.InstanceId]);
        var rebound = CastCostRemap.Rebind(cloned, force, game.Alice, [], game.Players);
        game.Script(game.Alice).QueueTargets([theirs]);

        (await game.ActAsync(game.Alice, rebound!)).Should().BeTrue();

        named.Zone.Should().Be(ZoneType.Exile);
        game.Alice.LifeTotal.Should().Be(19);
    }
}
