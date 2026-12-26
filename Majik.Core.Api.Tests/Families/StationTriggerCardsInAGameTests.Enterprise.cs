using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StationTriggerCardsInAGameTests
{
    private const string Enterprise = "Starship Enterprise";

    [Theory]
    [InlineData(2, "below")]
    [InlineData(4, "below")]
    [InlineData(2, "prevented")]
    [InlineData(4, "prevented")]
    [InlineData(2, "above")]
    [InlineData(4, "above")]
    [InlineData(2, "planeswalker")]
    [InlineData(4, "planeswalker")]
    [InlineData(2, "drop after firing")]
    [InlineData(4, "drop after firing")]
    [Validates(Enterprise, 4)]
    public async Task EnterpriseDrawsOnlyFromItsOwnHitAtSixteen(int seats, string hit)
    {
        using var game = EnterpriseGame(seats);
        var you = game.Alice;
        var defender = game.Players[^1];
        var ship = (Permanent)game.Place(you, Enterprise, ZoneType.Hand);
        game.AddMana(you, "{C}{C}{C}{C}{C}");
        Assert.True(await game.CastAsync(you, ship));
        await game.ResolveAsync();
        Assert.Contains(CardSubtype.Spacecraft, ship.GetEffectiveSubtypes());
        Assert.Contains(CardType.Artifact, game.Services.Effects.EffectiveTypes(ship));
        Assert.Equal(0, Charges(ship));

        // CR 603.2, 722.2a: Landfall is above the symbol, including before it is a creature.
        await game.EnterAsync(defender, "Island");
        await game.ResolveAsync();
        Assert.Equal(0, Charges(ship));
        for (var lands = 1; lands <= 3; lands++)
        {
            await game.EnterAsync(you, "Island");
            await game.ResolveAsync();
            Assert.Equal(lands * 4, Charges(ship));
        }

        var giant = (Permanent)game.Place(you, "Hill Giant");
        var station = Assert.Single(ship.Abilities.OfType<ActivatedAbility>());
        game.SetTurn(you, StepStateType.Upkeep);
        Assert.False(await game.ActivateAsync(you, station));
        Assert.False(giant.IsTapped);
        game.SetTurn(you, StepStateType.PreCombatMain);
        Assert.True(await game.ActivateAsync(you, station));
        Assert.True(giant.IsTapped);
        await game.ResolveAsync();
        Assert.Equal(15, Charges(ship));
        Assert.False(ship.IsEffectivelyCreature());
        Assert.False(ship.HasEffectiveKeyword("Flying"));
        Assert.False(await game.ActivateAsync(you, station)); // No other untapped creature can pay.

        var below = hit == "below";
        if (below)
        {
            // CR 722.2a: independent animation does not supply the 16+ abilities.
            game.Services.Effects.Register(TypeEffects.AddType(ship, CardType.Creature));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(ship, 4, 6));
        }
        else
        {
            var payer = (Permanent)game.Place(you, hit == "above" ? Bear : "Memnite");
            Assert.True(await game.ActivateAsync(you, station));
            Assert.True(payer.IsTapped);
            await game.ResolveAsync();
            Assert.Equal(hit == "above" ? 17 : 16, Charges(ship));
            Assert.False(await game.ActivateAsync(you, station)); // The untapped ship cannot station itself.
        }

        Assert.True(ship.IsEffectivelyCreature());
        Assert.Equal((4, 6), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
        Assert.Equal(!below, ship.HasEffectiveKeyword("Flying"));
        var ground = (Permanent)game.Place(defender, Bear);
        var blocks = CombatDeclarationRules.LegalBlocks([ship], [ground], game.Services.Effects);
        Assert.Equal(below, blocks.GetValueOrDefault(ground, []).Contains(ship));
        var hits = game.Record<CombatDamageDealtEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var onStack = game.Record<StackObjectAddedEvent>();
        object target = defender;
        if (hit == "planeswalker")
            target = game.Place(defender, "Jace Beleren");
        else if (!below)
            game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));

        if (hit == "drop after firing")
            game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
                Assert.Equal(3, firing.TriggeringAmount);
                Assert.Same(you, firing.Controller);
                Charge(ship, 15);
                Assert.False(ship.IsEffectivelyCreature());
                Assert.False(ship.HasEffectiveKeyword("Flying"));
                return PriorityAction.Pass;
            });

        await AttackWith(game, you, ship, target);
        var damage = Assert.Single(hits, combat => combat.Source == ship);
        if (hit == "planeswalker") Assert.Same(target, damage.Target);
        else Assert.Same(defender, damage.TargetPlayer);
        var drawsForHit = !below && hit != "planeswalker" ? 3 : 0;
        Assert.Equal(drawsForHit == 0 ? 4 : 3, damage.Amount);
        Assert.Equal(drawsForHit == 0 ? 0 : 1,
            onStack.Select(added => added.StackObject).OfType<TriggeredAbility>().Count(trigger => trigger.Source == ship));
        Assert.Equal(1 + drawsForHit, draws.Count); // Includes the draw step.
        Assert.All(draws, draw => Assert.Same(you, draw.Player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopiesOfTheEnterpriseEachUseTheirOwnCountersAndCombatHit(int seats)
    {
        using var game = EnterpriseGame(seats);
        var original = (Permanent)game.Place(game.Alice, Enterprise);
        Charge(original, 16);
        var first = (Permanent)game.Place(game.Alice, "Sol Ring");
        var second = (Permanent)game.Place(game.Bob, "Mind Stone");
        CopyEffects.RegisterCopy(game.Services.Effects, first, original);
        CopyEffects.RegisterCopy(game.Services.Effects, second, original);
        game.Leave(original, ZoneType.Exile);
        Assert.All(new[] { first, second }, copy =>
        {
            Assert.Equal(0, Charges(copy));
            Assert.False(copy.IsEffectivelyCreature());
        });

        Charge(first, 16);
        Charge(second, 15);
        Assert.False(second.HasEffectiveKeyword("Flying"));
        await AttackWith(game, game.Alice, first, game.Players[^1]);
        Assert.Equal(5, game.Alice.Zones.Hand.Count);
        Assert.Empty(game.Bob.Zones.Hand.GetCards());

        game.SetTurn(game.Bob);
        await game.EnterAsync(game.Bob, "Island");
        await game.ResolveAsync();
        Assert.Equal(19, Charges(second));
        Assert.Equal(16, Charges(first));
        Assert.True(second.HasEffectiveKeyword("Flying"));
        await AttackWith(game, game.Bob, second, game.Alice, turn: 3);
        Assert.Equal(5, game.Bob.Zones.Hand.Count);
        Assert.Equal(5, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BotStationsEnterpriseAndAttacksWithItToDraw(int seats)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Colossal Dreadmaw", 8).ToArray());
        using var game = new TestGame(deck, carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var ship = (Permanent)game.Place(game.Alice, Enterprise);
        ship.ClearSummoningSickness();
        var bear = (Permanent)game.Place(game.Alice, Bear);
        bear.ClearSummoningSickness();
        Charge(ship, 14);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 1)));
        var hits = game.Record<CombatDamageDealtEvent>();
        var draws = game.Record<CardDrawnEvent>();

        await game.RunTurnAsync(game.Alice).WaitAsync(HangGuard.Bound);

        Assert.True(bear.IsTapped);
        Assert.Equal(16, Charges(ship));
        Assert.Equal(4, Assert.Single(hits, hit => hit.Source == ship && hit.TargetPlayer is not null).Amount);
        Assert.Equal(5, draws.Count);
        Assert.All(draws, draw => Assert.Same(game.Alice, draw.Player));
        Assert.False(game.Alice.HasLost);
    }

    private static int Charges(Permanent ship) => ship.Counters.Count(CounterType.Charge);

    private static TestGame EnterpriseGame(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }

    private static Task AttackWith(TestGame game, Player controller, Permanent ship, object target, int turn = 2)
    {
        ship.ClearSummoningSickness();
        game.Script(controller).QueueAttackers(new CombatPlan([new(ship, target)]));
        return game.RunTurnAsync(controller, turn);
    }
}
