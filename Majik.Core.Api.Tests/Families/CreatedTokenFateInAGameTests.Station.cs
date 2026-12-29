using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreatedTokenFateInAGameTests
{
    internal const string Cruiser = "D-7 Battle Cruiser";

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [Validates(Stargazer, 3)]
    public async Task StargazerAttacksWithItsTokenOnlyWhenStationed(int seats, bool stationed)
    {
        using var game = TableWithDeck(seats);
        var ship = (Permanent)game.Place(game.Alice, Stargazer);
        var power = stationed ? 6 : 5;
        var payer = (Permanent)game.Place(game.Alice, new Creature("Station Payer", "", power, power));
        game.SetTurn(game.Alice);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(ship.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.True(payer.IsTapped);
        Assert.Equal(power, ship.Counters.Count(CounterType.Charge));
        Assert.Equal(stationed, ship.IsEffectivelyCreature());
        Assert.Equal(stationed, ship.HasEffectiveKeyword("Flying"));
        if (!stationed)
        {
            game.Services.Effects.Register(TypeEffects.AddType(ship, CardType.Creature));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(ship, 4, 3));
        }
        if (stationed) await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");

        var arrivals = new List<Permanent>();
        var declarations = game.Record<CreatureAttacksEvent>();
        var moves = game.Record<CardMovedEvent>();
        var exiles = game.Record<CardsMovedTogetherEvent>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } token })
                arrivals.Add(token);
        });
        var checkedBatch = false;
        if (stationed)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
            {
                checkedBatch = true;
                var waiting = Assert.Single(Waiting(game));
                Assert.Same(ship, waiting.Source);
                Assert.Same(game.Alice, waiting.Controller);
                Assert.Equal(2, waiting.About.Named.Count);
                Assert.All(arrivals, token =>
                {
                    Assert.Same(game.Alice, token.Controller);
                    Assert.True(token.IsTapped);
                    Assert.False(Assert.IsType<Attack>(game.Game.Combat!.AttackOf(token)).Declared);
                    Assert.Equal((4, 3), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                    Assert.Contains(CardType.Artifact, token.CardTypes);
                    Assert.Contains(CardSubtype.Spacecraft, token.GetEffectiveSubtypes());
                    Assert.Contains(CardSubtype.Illusion, token.GetEffectiveSubtypes());
                    Assert.Empty(token.GetEffectiveColors());
                    Assert.True(token.HasEffectiveKeyword("Flying"));
                    Assert.Empty(token.Abilities.OfType<ActivatedAbility>());
                });
                return PriorityAction.Pass;
            });
            if (seats == 4)
            {
                game.Script(game.Alice).QueueChoice(_ => [game.Carol]);
                game.Script(game.Alice).QueueChoice(_ => [game.Bob]);
            }
        }
        AttackWith(game, ship);
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        Assert.Single(declarations);
        Assert.Equal(stationed ? 2 : 0, arrivals.Count);
        Assert.Equal(stationed, checkedBatch);
        Assert.Equal(stationed ? 2 : 0, moves.Count(move => move.ToZone == ZoneType.Exile
            && move.Card is Permanent token && arrivals.Contains(token)));
        if (stationed)
            Assert.Single(exiles, batch => batch.Moves.Moves.Count(move => move.ToZone == ZoneType.Exile
                && move.ArrivedCard is Permanent { IsToken: true }) == 2);
        Assert.Empty(Waiting(game));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Cruiser, 2)]
    public async Task CruiserCreatesItsWarriorAtThreeAndBecomesAFlyerAtEight(int seats)
    {
        using var game = TableWithDeck(seats);
        var ship = (Permanent)game.Place(game.Alice, Cruiser);
        game.SetTurn(game.Alice);
        var station = Assert.Single(ship.Abilities.OfType<ActivatedAbility>());
        var payer = (Permanent)game.Place(game.Alice, new Creature("Station Payer", "", 3, 3));
        Assert.True(await game.ActivateAsync(game.Alice, station));
        await game.ResolveAsync();
        Assert.True(payer.IsTapped);
        Assert.Equal(3, ship.Counters.Count(CounterType.Charge));
        Assert.False(ship.IsEffectivelyCreature());
        Assert.False(ship.HasEffectiveKeyword("Flying"));
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var token = Assert.Single(Tokens(game));
        Assert.Equal((2, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        Assert.True(token.HasEffectiveKeyword("Haste"));
        Assert.Contains(CardSubtype.Klingon, token.GetEffectiveSubtypes());
        Assert.Contains(CardSubtype.Warrior, token.GetEffectiveSubtypes());
        await game.BeginStepAsync(StepStateType.End);
        Assert.False(token.IsPresentOnBattlefield);
        game.SetTurn(game.Alice);
        var second = (Permanent)game.Place(game.Alice, new Creature("Station Payer", "", 5, 5));
        Assert.True(await game.ActivateAsync(game.Alice, station));
        await game.ResolveAsync();
        Assert.True(second.IsTapped);
        Assert.Equal(8, ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.IsEffectivelyCreature());
        Assert.True(ship.HasEffectiveKeyword("Flying"));
    }

    private static TestGame TableWithDeck(int seats)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 12)]);
        return seats == 2 ? new TestGame(seat, seat) : new TestGame(seat, seat, seat, dave: seat);
    }

    private static void AttackWith(TestGame game, Permanent attacker)
    {
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
    }

    private static Permanent[] Tokens(TestGame game) =>
        [.. game.Players.SelectMany(player => player.Zones.Battlefield.CardsView)
            .OfType<Permanent>().Where(card => card.IsToken)];

    private static IEnumerable<DelayedTriggeredAbility> Waiting(TestGame game) =>
        game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().Where(ability => ability.Program is
            TriggerProgram.EndOfCombatExileProgram or TriggerProgram.EndOfCombatSacrificeProgram
            or TriggerProgram.NextEndStepExileProgram or TriggerProgram.NextEndStepSacrificeProgram);
}
