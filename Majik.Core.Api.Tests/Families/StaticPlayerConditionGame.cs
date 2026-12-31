using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Play the facts a static player condition reads, keeping the same source on the battlefield (CR 611.3a).</summary>
internal static class StaticPlayerConditionGame
{
    internal static bool Handles(ObjectFilter filter) => filter switch
    {
        ObjectFilter.PlayerCount { Condition.Who: ConditionDef.CountSubject.You or ConditionDef.CountSubject.AnOpponent }
            or ObjectFilter.YouHoldTheBlessing or ObjectFilter.YouHoldTheCrown
            or ObjectFilter.YouCompletedDungeon or ObjectFilter.YouHoldInitiative
            or ObjectFilter.TurnCountAtLeast { CanProject: true }
            or ObjectFilter.Not(ObjectFilter.TurnCountAtLeast { CanProject: true }) => true,
        ObjectFilter.And(var a, var b) => Handles(a) && Handles(b),
        _ => false,
    };

    internal static async Task PrepareFalse(TestGame game, Player player, ObjectFilter filter)
    {
        switch (filter)
        {
            case ObjectFilter.PlayerCount { Condition: var count }:
                var outside = count.Comparison == ConditionDef.CountComparison.AtLeast ? count.Count - 1 : count.Count + 1;
                IEnumerable<Player> subjects = count.Who == ConditionDef.CountSubject.You ? [player] :
                    game.Players.Where(foe => ContextOpponents.AreOpposed(player, foe));
                foreach (var subject in subjects)
                {
                    if (count.Measure == ConditionDef.CountMeasure.Hand) ConditionArrangement.SetHand(game, subject, outside);
                    else if (count.Measure == ConditionDef.CountMeasure.Life) subject.SetLifeTotal(Math.Max(1, outside));
                }
                break;
            case ObjectFilter.Not(ObjectFilter.TurnCountAtLeast { Count.Fact: QuantityDef.TurnFact.SpellsCast }):
                await CastOne(game, player);
                break;
            case ObjectFilter.And(var left, var right):
                await PrepareFalse(game, player, left);
                await PrepareFalse(game, player, right);
                break;
        }
    }

    internal static async Task<Func<Task>> Enable(TestGame game, Player player, Permanent source, ObjectFilter filter)
    {
        using var scope = game.Game.EnterScope();
        switch (filter)
        {
            case ObjectFilter.PlayerCount { Condition: var count }:
                var subject = Subject(game, player, count);
                if (count.Measure == ConditionDef.CountMeasure.Hand)
                    return Undo(ConditionArrangement.SetHand(game, subject, count.Count));
                if (count.Measure == ConditionDef.CountMeasure.Poison)
                {
                    subject.AddPoisonCounters(count.Count);
                    return Undo(() => subject.RemoveCounters(CounterType.Poison, count.Count));
                }
                var before = subject.LifeTotal;
                subject.SetLifeTotal(count.Count);
                return Undo(() => subject.SetLifeTotal(before));
            case ObjectFilter.TurnCountAtLeast turn:
                for (var i = turn.Count.For(player); i < turn.Minimum; i++)
                {
                    if (turn.Count.Fact == QuantityDef.TurnFact.CardsDrawn)
                    {
                        game.Place(player, "Island", ZoneType.Library);
                        await Fx.DrawCardsAsync(player, 1, ResolutionContext.For(player, null, game.Context(player), null));
                    }
                    else await CastOne(game, player);
                }
                return () => NextTurn(game, player);
            case ObjectFilter.Not(ObjectFilter.TurnCountAtLeast):
                await NextTurn(game, player);
                return () => CastOne(game, player);
            case ObjectFilter.YouHoldTheBlessing:
                var ascend = CardDefinition.Creature("Ascend Fixture", "{2}", 2, 2)
                    .WithAbility(new AbilityDef.Keyword("Ascend")).Build();
                var witness = game.Place(player, (Permanent)DefinitionBuild.Build(ascend, player));
                while (player.Zones.Battlefield.Count < 10) game.Place(player, "Forest");
                player.HasCitysBlessing.Should().BeTrue();
                game.Leave(witness, ZoneType.Exile);
                return Undo(() => game.Services.Effects.Register(ControlEffects.Gain(source, Other(game, player))));
            case ObjectFilter.YouCompletedDungeon:
                await DungeonGameBoard.Finish(game, player);
                return Undo(() => game.Services.Effects.Register(ControlEffects.Gain(source, Other(game, player))));
            case ObjectFilter.YouHoldInitiative:
                new HasInitiativeConditionGame().Set(game, player, HasInitiativeConditionGame.Words, true);
                return Undo(() => new HasInitiativeConditionGame().Set(game, player, HasInitiativeConditionGame.Words, false));
            case ObjectFilter.YouHoldTheCrown:
                game.Game.BecomeMonarch(player);
                return Undo(() => game.Game.BecomeMonarch(Other(game, player)));
            case ObjectFilter.And(var left, var right):
                var undoLeft = await Enable(game, player, source, left);
                var undoRight = await Enable(game, player, source, right);
                return async () => { await undoRight(); await undoLeft(); };
            default:
                throw new NotSupportedException($"No game changes {filter}.");
        }
    }

    private static async Task NextTurn(TestGame game, Player player)
    {
        var other = Other(game, player);
        game.Place(other, "Forest", ZoneType.Library);
        await game.RunTurnAsync(other);
    }

    private static async Task CastOne(TestGame game, Player player)
    {
        game.SetTurn(player);
        var spell = game.Place(player, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(player, "R");
        (await game.CastAsync(player, spell, Other(game, player))).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static Player Subject(TestGame game, Player player, ConditionDef.PlayerCount count) =>
        count.Who == ConditionDef.CountSubject.You ? player : Other(game, player);

    private static Player Other(TestGame game, Player player) =>
        game.Players.First(foe => ContextOpponents.AreOpposed(player, foe));

    private static Func<Task> Undo(Action undo) => () =>
    {
        undo();
        return Task.CompletedTask;
    };
}
