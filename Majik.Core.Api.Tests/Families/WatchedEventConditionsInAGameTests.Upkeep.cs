using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedEventConditionsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("First Response", 1)]
    [Validates("Feast on the Fallen", 1)]
    public async Task LastTurnRemembersWhoLostLifeEvenIfItWasRegained(int seats)
    {
        foreach (var kind in new[] { "none", "you", "opponent" })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            var response = (Permanent)game.Place(you, "First Response");
            var feast = (Permanent)game.Place(you, "Feast on the Fallen");
            var creature = Bear(game, you);
            game.Script(you).QueueTargets([creature]);
            game.Script(opponent).QueuePriorityAt(StepStateType.EndStep, _ =>
            {
                Assert.False(HasFired(game, response));
                Assert.False(HasFired(game, feast));
                if (kind != "none")
                {
                    var loses = kind == "you" ? you : opponent;
                    loses.LoseLife(1);
                    loses.GainLife(1);
                }
                return PriorityAction.Pass;
            });
            await game.RunTurnAsync(opponent, 2);
            Assert.Equal(0, creature.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Empty(you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken));
            await game.RunTurnAsync(opponent, 3);
            Assert.Equal(kind == "opponent" ? 1 : 0, creature.Counters.Count(CounterType.PlusOnePlusOne));
            var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken).ToArray();
            Assert.Equal(kind == "you" ? 1 : 0, tokens.Length);
            if (tokens.Length > 0)
            {
                var soldier = tokens[0];
                Assert.Contains(CardSubtype.Soldier, soldier.GetEffectiveSubtypes());
                Assert.Equal(1, soldier.GetEffectivePower());
                Assert.Equal(1, soldier.GetEffectiveToughness());
            }
            await game.RunTurnAsync(opponent, 4);
            Assert.Equal(kind == "opponent" ? 1 : 0, creature.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(tokens.Length, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(p => p.IsToken));
        }
    }

    // Eldritch Moon release ruling: the Aura itself counts as one of the spells.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Call of the Full Moon", 1)]
    [Validates("Call of the Full Moon", 2)]
    [Validates("Call of the Full Moon", 3)]
    public async Task TheAuraCountsTwoCastsByOnePlayerAndCountsItself(int seats)
    {
        foreach (var sameCaster in new[] { true, false })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var opponent = game.Players[^1];
            var bearer = Bear(game, you);
            var aura = (Permanent)game.Place(you, "Call of the Full Moon", ZoneType.Hand);
            var caster = sameCaster ? you : opponent;
            var spell = game.Place(caster, "Opt", ZoneType.Hand);
            game.Script(you).QueueTargets([bearer]);
            game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
            {
                game.AddMana(you, "{1}{R}");
                return new PriorityAction.CastSpell(aura, []);
            });
            game.Script(caster).QueuePriorityAt(StepStateType.EndStep, _ =>
            {
                game.AddMana(caster, "{U}");
                return new PriorityAction.CastSpell(spell, []);
            });
            await game.RunTurnAsync(you, 2);
            Assert.Same(bearer, aura.Enchanted);
            Assert.Equal(5, bearer.GetEffectivePower());
            Assert.Equal(4, bearer.GetEffectiveToughness());
            Assert.True(bearer.HasEffectiveKeyword("Trample"));
            Assert.Equal(ZoneType.Graveyard, spell.Zone);
            await game.RunTurnAsync(opponent, 3);
            Assert.Equal(sameCaster ? ZoneType.Graveyard : ZoneType.Battlefield, aura.Zone);
            Assert.Equal(sameCaster ? 2 : 5, bearer.GetEffectivePower());
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Ophiomancer", 1)]
    public async Task ThePrintedSnakeWatchesAnotherPlayersUpkeep(int seats)
    {
        using var game = Seats(seats);
        var source = (Permanent)game.Place(game.Alice, "Ophiomancer");
        game.SetTurn(game.Players[^1]);
        await game.BeginStepAsync(StepStateType.Upkeep);
        var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsToken).ToArray();
        Assert.Equal(1, tokens.Length);
        var snake = tokens[0];
        Assert.Contains(CardSubtype.Snake, snake.GetEffectiveSubtypes());
        Assert.True(snake.HasEffectiveKeyword("Deathtouch"));
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(1, game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(p => p.IsToken));
        Assert.Same(game.Alice, source.Controller);
    }
}
