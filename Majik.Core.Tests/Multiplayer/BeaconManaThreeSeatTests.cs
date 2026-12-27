using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class BeaconManaThreeSeatTests
{
    private const string Beacon = "The Beacon of Kahless";

    [Fact]
    [ThreeSeatProof(Beacon, 2, OpponentWordings.AnOpponent)]
    public async Task TheBeaconCanPayForACastAfterAttackingBothOpponents()
    {
        var seat = new TestSeat(Deck: ["Island", "Island", "Island", "Island"]);
        using var game = new TestGame(seat, seat, seat);
        var you = game.Alice;
        var beacon = (Permanent)game.Place(you, Beacon);
        var spell = game.Place(you, "Coral Merfolk", ZoneType.Hand);
        var attackers = new[] { game.Bob, game.Carol }.Select(opponent =>
        {
            var creature = (Permanent)game.Place(you, "Grizzly Bears");
            creature.ClearSummoningSickness();
            return new AttackerDeclaration(creature, opponent);
        });
        game.Script(you).QueueAttackers(new CombatPlan([.. attackers]));
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ => new PriorityAction.CastSpell(spell, []));
        var outputs = new List<ManaCost>();
        game.Services.EventBus.Subscribe<ManaAbilityActivatedEvent>(e =>
        {
            if (e.Ability.Source == beacon) outputs.Add(e.ManaGenerated);
        });

        await game.RunTurnAsync(you);

        Assert.Equal(ManaCost.Parse("UU"), Assert.Single(outputs));
        Assert.True(beacon.IsTapped);
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
    }
}
