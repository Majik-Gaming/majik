using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackingTokenBatchInAGameTests
{
    internal const string Words =
        "for each opponent you attacked this turn, create a tapped and attacking 2/1 red Klingon Warrior creature token with haste";
    internal const string Rite = "Rite of Ascension";

    [Fact]
    public void TheHistoricalOperandHasOneReaderAndRoundTrips()
    {
        var grammar = Grammar.Engine.Start();
        var effect = Assert.IsType<EffectDef.CreateCreatureTokens>(
            grammar.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, new Phrase(Words)));
        Assert.IsType<QuantityDef.OpponentsAttackedThisTurn>(effect.Count);
        Assert.Null(effect.OpponentMultiplier);
        Assert.Equal(Words, grammar.Render(NodeKind.Effect, effect));
        Assert.NotNull(TriggerProductGame.TryFrame("Whenever you attack", Words));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffects.SecondEffectCase]
    public async Task ADeclarationMakesOneReplaceableBatchThatCanBeBlocked(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Rite], EmbeddedCardRepository.Shared, seats));
        using var game = Table(seats, playersGame: true);
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        await ScenarioKit.Cast(game, game.Alice, Rite, "2RW");
        await game.ResolveAsync();
        var blocker = (Permanent)game.Place(game.Bob, new Creature("Fixture Blocker", "", 0, 4));
        Permanent? blocked = null;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.DeclareBlockers) return;
            blocked = Tokens(game).Last();
            game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, blocked)]));
        });
        var actuallyBlocked = false;
        game.Services.EventBus.Subscribe<BlockersDeclaredEvent>(_ => actuallyBlocked = blocked!.IsBlocked());
        var attackers = new[] { Attacker(game), Attacker(game), Attacker(game) };
        var secondDefender = game.Players[Math.Min(2, seats - 1)];
        var walker = seats == 4 ? game.Place(game.Players[3], new Planeswalker("Fixture Walker", "", 8)) : null;
        var expected = seats == 2 ? 2 : 4;
        var events = game.Record<CardMovedEvent>();
        var declared = game.Record<CreatureAttacksEvent>();
        var seen = 0;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is not { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } token }) return;
            var attack = Assert.IsType<Attack>(game.Game.Combat!.AttackOf(token));
            Assert.False(attack.Declared);
            Assert.True(token.IsTapped);
            Assert.True(CombatAbilities.HasHaste(token));
            Assert.Equal(expected, Tokens(game).Length);
            Assert.Equal(seen++ == 0 && walker is Permanent pw ? AttackTarget.Planeswalker(pw) : AttackTarget.Player(game.Bob),
                attack.Target);
        });

        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(attackers[0], game.Bob), new(attackers[1], game.Bob),
            new(attackers[2], secondDefender)]));
        if (walker is not null)
        {
            script.QueueChoice(_ => [walker]);
            for (var i = 1; i < expected; i++) script.QueueChoice(_ => [game.Bob]);
        }
        game.SetTurn(game.Alice);
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(3, declared.Count);
        Assert.Equal(expected, seen);
        Assert.True(actuallyBlocked);
        Assert.NotNull(Assert.Single(events.Where(e => e.Card is Permanent { IsToken: true })
            .Select(e => e.Simultaneous).Distinct()));
        Assert.Equal(seats == 2 ? 1 : 2, new QuantityDef.OpponentsAttackedThisTurn().For(game.Alice));
    }

    private static TestGame Table(int seats, bool playersGame = false)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 12)]);
        return seats == 2 ? new TestGame(seat, seat, playersGame: playersGame)
            : new TestGame(seat, seat, seat, dave: seat, playersGame: playersGame);
    }

    private static Permanent Attacker(TestGame game)
    {
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        creature.ClearSummoningSickness();
        return creature;
    }

    private static Permanent[] Tokens(TestGame game) =>
        [.. game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken)];
}
