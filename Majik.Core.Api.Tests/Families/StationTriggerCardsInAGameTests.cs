using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("whole station ships at the printed charge gate and trigger behavior in combat")]
public sealed partial class StationTriggerCardsInAGameTests
{
    private const string Galileo = "Shuttlecraft Galileo";
    private const string Dreadnought = "Dawnsire, Sunstar Dreadnought";
    private const string Seedship = "Sledge-Class Seedship";
    private const string Vessel = "Type-03 Borg Vessel";
    private const string Bear = "Grizzly Bears";

    [Theory]
    [InlineData(2, 0, "none")]
    [InlineData(2, 1, "none")]
    [InlineData(2, 7, "one target leaves")]
    [InlineData(4, 0, "none")]
    [InlineData(4, 1, "drop after firing")]
    [InlineData(4, 7, "none")]
    [InlineData(4, 7, "blink")]
    [InlineData(4, 7, "all targets leave")]
    [InlineData(4, 7, "too many targets")]
    [InlineData(2, 1, "nonattacker")]
    [InlineData(4, 0, "loses abilities")]
    [InlineData(2, 0, "below")]
    [InlineData(4, 0, "drop before firing")]
    [Validates(Galileo, 4)]
    public async Task GalileoOffersUpToSevenAttackersAtSix(int seats, int chosen, string change) =>
        await GalileoAttack(seats, chosen, change);

    private static async Task GalileoAttack(int seats, int chosen, string change = "none")
    {
        using var game = Seats(seats);
        var ship = (Permanent)game.Place(game.Alice, Galileo);
        var below = change is "below" or "drop before firing";
        if (change == "below") Charge(ship, 5);
        else await Station(game, ship, 6);
        if (change == "drop before firing") Charge(ship, 5);
        Assert.Equal(!below, ship.HasEffectiveKeyword("Flying"));

        // CR 722.2a: an independent animation makes it able to attack at five and still grants no attack trigger.
        if (below)
        {
            game.Services.Effects.Register(TypeEffects.AddType(ship, CardType.Creature));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(ship, 3, 3));
        }
        Assert.Equal((3, 3), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
        game.Enter(game.Alice, "Mountain");
        await game.ResolveAsync();
        var officer = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), p => p.Name == "Officer Token");
        Assert.Equal((1, 1), (officer.GetEffectivePower(), officer.GetEffectiveToughness()));
        Assert.Equal([ManaColor.Red], officer.GetEffectiveColors());
        Assert.Contains(CardSubtype.Officer, officer.GetEffectiveSubtypes());
        if (change == "loses abilities")
        {
            var silencer = (Permanent)game.Place(game.Bob, "Mox Sapphire");
            game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(silencer, ObjectFilter.Is(CardType.Artifact)));
            Assert.True(ship.IsEffectivelyCreature());
            Assert.False(ship.HasEffectiveKeyword("Flying"));
        }

        var attackers = Enumerable.Range(0, 8).Select(_ => (Permanent)game.Place(game.Alice, Bear)).ToArray();
        var nonattacker = (Permanent)game.Place(game.Alice, Bear);
        Attack(game, [.. attackers.Prepend(ship)]);
        var script = game.Script(game.Alice);
        var offers = 0;
        script.OtherTargets = request =>
        {
            offers++;
            Assert.Equal((0, 7), (request.MinTargets, request.MaxTargets));
            Assert.Equal(9, request.LegalCandidates.Count);
            Assert.DoesNotContain(nonattacker, request.LegalCandidates);
            if (offers == 1 && change == "too many targets") return [.. attackers];
            if (offers == 1 && change == "nonattacker") return [nonattacker];
            return [.. attackers.Take(chosen)];
        };
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            if (change == "drop after firing") Charge(ship, 5);
            if (change == "blink")
            {
                game.Services.Zones.MoveCard(ship, ZoneType.Battlefield, ZoneType.Exile);
                game.Services.Zones.MoveCard(ship, ZoneType.Exile, ZoneType.Battlefield);
                Assert.Equal(0, ship.Counters.Count(CounterType.Charge));
            }
            if (change is "one target leaves" or "all targets leave")
                foreach (var attacker in attackers.Take(change == "one target leaves" ? 1 : chosen))
                    game.Services.Zones.MoveCard(attacker, ZoneType.Battlefield, ZoneType.Exile);
            return PriorityAction.Pass;
        });
        var checkedFlying = false;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            checkedFlying = true;
            for (var i = 0; i < attackers.Length; i++)
                Assert.Equal(i < chosen && attackers[i].Zone == ZoneType.Battlefield, attackers[i].HasEffectiveKeyword("Flying"));
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        var expectedOffers = change switch
        {
            "too many targets" or "nonattacker" => 2,
            "loses abilities" => 0,
            _ => below ? 0 : 1,
        };
        Assert.Equal(expectedOffers, offers);
        Assert.True(checkedFlying);
    }

    [Theory]
    [InlineData(Galileo)]
    [InlineData(Dreadnought)]
    [InlineData(Seedship)]
    [InlineData(Vessel)]
    public void TheWholeShipsPassStrictAdmission(string name) => Assert.Null(CardImplementation.RefusalOf(name));
}
