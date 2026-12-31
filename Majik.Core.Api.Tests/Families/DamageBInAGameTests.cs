using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class DamageBInAGameTests
{
    [Theory]
    [InlineData("Guard Gomazoa", 2, 3, 1)]
    [InlineData("Guard Gomazoa", 4, 3, 1)]
    [InlineData("Fog Bank", 2, 4, 0)]
    [InlineData("Fog Bank", 4, 4, 0)]
    public async Task StandingPreventionDoesNotChangeTrampleAssignment(string name, int seats, int excess, int outgoing)
    {
        using var game = WithDefinitions(seats, name);
        var defender = game.Alice;
        var raider = game.Players[^1];
        var blocker = (Permanent)await game.EnterAsync(defender, name);
        var attacker = (Permanent)game.Place(raider, "Colossal Dreadmaw");
        var hits = game.Record<CombatDamageDealtEvent>();
        game.Script(raider).QueueAttackers(new CombatPlan([new(attacker, defender)]));
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, attacker)]));

        await game.RunTurnAsync(raider);

        Assert.Equal(20 - excess, defender.LifeTotal);
        Assert.True(blocker.IsPresentOnBattlefield);
        Assert.DoesNotContain(hits, hit => hit.TargetCard == blocker);
        Assert.Equal(outgoing, hits.Where(hit => hit.SourceCard == blocker).Sum(hit => hit.Amount));
        Assert.All(game.Players.Skip(1), player => Assert.Equal(20, player.LifeTotal));
    }

    private static TestGame WithDefinitions(int seats, params string[] names)
    {
        var definitions = new Dictionary<string, CardDefinition>();
        foreach (var name in names)
        {
            var card = EmbeddedCardRepository.Shared.GetByName(name)!;
            var generated = DefinitionGenerator.GenerateReplacing(card);
            Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
            definitions.Add(name, generated.Card!.Definition);
        }
        var seat = new TestSeat(Deck: ["Forest", "Forest"]);
        var extra = seats == 4 ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra, definitions: definitions);
    }
}
