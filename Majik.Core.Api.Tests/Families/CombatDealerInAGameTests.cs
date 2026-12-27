using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDealerInAGameTests
{
    internal const string Card = "Right of Vengeance";
    internal const string Head = WatchedCombatDamageEventGame.HitsYou;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SimultaneousDealersEachDieAndProduceAToken(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Bob;
        var first = CombatDamageHits.Attacker(game, foe, "");
        var second = CombatDamageHits.Attacker(game, foe, "");
        game.SetTurn(foe);
        var spell = game.Place(you, Card, ZoneType.Hand);
        game.Script(foe).QueueAttackers(new CombatPlan([new(first, you), new(second, you)]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(you, "CCCW");
            return new PriorityAction.CastSpell(spell, []);
        });

        await game.RunTurnAsync(foe);

        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(18, you.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(2, you.Zones.Battlefield.GetCards().OfType<Permanent>().Count(card => card.IsToken));
    }
}
