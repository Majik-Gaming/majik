using Majik.Bot.Combat;
using Majik.Bot.Evaluation;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>What a block saves when an ability watches the hit (CR 510.2, 603.2, 704.5c).</summary>
public sealed class WatchedHitBlockTests
{
    [Fact]
    public void TheRegularHitUsesTheShieldLeftByFirstStrike()
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Striker", "", 1, 4).WithKeyword("Double strike").WithKeyword("Deathtouch").Build(), game.Alice));
        game.Place(game.Alice, "Fynn, the Fangbearer");
        game.Services.Replacements.Register(new FiniteDamageShield(game.Bob, 1));

        var costs = CombatHitBlockValue.Unblocked(game.Bob, [attacker]);

        Assert.Equal(2, costs[attacker].Poison);
    }

    [Fact]
    public void EachWatchedHitUsesItsOwnDamageAfterPrevention()
    {
        using var game = new TestGame();
        var hit = new TriggerDef.WatchedDamage(new(DamageSubjectKind.Self),
            new(DamageSubjectKind.Player, TriggerPlayer.AnOpponent), DamageFrequency.Pair);
        var tokens = new EffectDef.CreateCreatureTokens(new QuantityDef.TriggeringEventAmount(TriggerAmountKind.DamageDealt),
            1, 1, ManaColor.Green, Seq.Of(CardSubtype.Insect), default);
        var definition = CardDefinition.Creature("Striker", "", 4, 4).WithKeyword("Double strike")
            .WithAbility(new TriggeredAbilityDef(hit, tokens)).Build();
        var attacker = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var reduced = CombatHitBlockValue.For(game.Bob, attacker, 3).Points;
        var full = CombatHitBlockValue.For(game.Bob, attacker, 4).Points;
        Assert.InRange(reduced, 1, full - 1);
        game.Services.Replacements.Register(new FiniteDamageShield(game.Bob, 1));

        var costs = CombatHitBlockValue.Unblocked(game.Bob, [attacker]);

        Assert.Equal(reduced + full, costs[attacker].Points);
    }

    // Toxic 2 gives its counters with the damage, and the ability gives another (CR 702.164c).
    [Theory]
    [InlineData(0, false)]
    [InlineData(6, false)]
    [InlineData(7, true)]
    public void ThePlanThatDiesToToxicAndTheAbilityTogetherIsNotPicked(int poison, bool blocks)
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, "Necrogen Rotpriest");
        var blocker = (Permanent)game.Place(game.Bob, "Birds of Paradise");
        game.Bob.AddPoisonCounters(poison);
        BlockPlan[] plans = [BlockPlan.None, new([new(blocker, attacker)])];
        var weights = ArchetypeWeights.Default with { LifeDelta = 0 };

        var best = BlockCombatEval.PickBest(plans, [attacker], game.Bob.LifeTotal, weights, defender: game.Bob);

        Assert.Equal(blocks, best.Blockers.Count > 0);
    }
}
