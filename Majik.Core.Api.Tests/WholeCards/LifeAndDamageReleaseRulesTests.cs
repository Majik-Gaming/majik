using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class LifeAndDamageReleaseRulesTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [Validates("Ethereal Champion", 1)]
    [Validates("Martyrs' Tomb", 1)]
    public async Task LifeBuysOnePointOfPreventionPerActivation(int seats, bool targeted)
    {
        var price = targeted ? 2 : 1;
        using var limit = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(new TestSeat(Life: 2 * price + 1, Deck: ScenarioKit.Library),
            new TestSeat(Deck: ScenarioKit.Library));
        var you = game.Alice;
        var source = (Permanent)game.Place(you, targeted ? "Martyrs' Tomb" : "Ethereal Champion");
        var recipient = targeted ? (Permanent)game.Place(you, "Grizzly Bears") : source;
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        object[] targets = targeted ? [recipient] : [];
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", recipient);
        Assert.True(await game.ActivateAsync(you, ability, targets));
        Assert.True(await game.ActivateAsync(you, ability, targets));
        if (targeted) Assert.False(await game.ActivateAsync(you, ability, targets));
        Assert.Equal(1, you.LifeTotal);
        await game.ResolveAsync();

        // Rules 119.4 and 615.7: the price is paid before resolution and each activation buys one point.
        Assert.Equal(1, recipient.MarkedDamage);
        Assert.True(recipient.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Metropolis Reformer", 2)]
    [Validates("Metropolis Reformer", 3)]
    public async Task PlayerHexproofStillAllowsOwnSpellsAndLethalDamageStillGainsLife(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var reformer = game.Place(you, "Metropolis Reformer");
        var bolt = game.Place(foe, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(foe, "R");
        // Rule 702.11c: only an opponent's spell or ability is kept off the player.
        Assert.DoesNotContain(you, TargetEvaluator.Candidates(TargetSpec.Target("any target"), game.Context(foe),
            new TargetChooser(foe, bolt)));
        await ScenarioKit.Cast(game, you, "Lightning Bolt", "R", you);
        await game.ResolveAsync();
        Assert.Equal(17, you.LifeTotal);
        Assert.True(await game.CastAsync(foe, bolt, reformer));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, reformer.Zone);
        Assert.Equal(20, you.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Spiteful Sliver", 1)]
    public async Task GrantedSliverTriggersStaySeparateAndDealDamageFromTheInjuredSliver(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(you, "Spiteful Sliver");
        game.Place(you, "Spiteful Sliver");
        var injured = (Permanent)game.Place(foe, "Metallic Sliver");
        game.Services.Effects.Register(ControlEffects.Gain(injured, you));
        var walker = game.Place(foe, "Jace Beleren");
        game.Services.Replacements.Register(new FiniteDamageShield(injured, 1));
        game.Script(you).QueueTargets([foe]);
        game.Script(you).QueueTargets([walker]);
        var damage = game.Record<DamageDealtEvent>();
        await ScenarioKit.Cast(game, foe, "Lightning Bolt", "R", injured);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, injured.Zone);
        var granted = damage.Where(hit => ReferenceEquals(hit.SourceCard, injured)).ToArray();
        Assert.Equal(2, granted.Length);
        Assert.All(granted, hit => Assert.Equal(2, hit.Amount));
        Assert.Single(granted, hit => ReferenceEquals(hit.TargetPlayer, foe));
        Assert.Single(granted, hit => ReferenceEquals(hit.TargetCard, walker));
        Assert.Equal(18, foe.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, walker.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Power Fist", 1)]
    [Validates("Power Fist", 2)]
    public async Task TheEquippedCreatureCountsActualDamageToAPlayerAfterChangingController(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var fist = (Permanent)game.Place(you, "Power Fist");
        var bearer = (Permanent)game.Place(you, "Hill Giant");
        game.SetTurn(you);
        game.AddMana(you, "CC");
        Assert.True(await game.ActivateAsync(you, Assert.Single(fist.Abilities.OfType<ActivatedAbility>()), bearer));
        await game.ResolveAsync();
        Assert.Same(bearer, fist.AttachedTo);
        Assert.True(CombatAbilities.HasKeyword(bearer, "Trample"));
        game.Services.Effects.Register(ControlEffects.Gain(bearer, foe));
        game.Services.Replacements.Register(new FiniteDamageShield(you, 1));
        bearer.ClearSummoningSickness();
        game.Script(foe).QueueAttackers(new CombatPlan([new AttackerDeclaration(bearer, you)]));
        await game.RunTurnAsync(foe);

        Assert.Equal(18, you.LifeTotal);
        Assert.Equal(2, bearer.Counters.Count(CounterType.PlusOnePlusOne));

        var walker = (Planeswalker)game.Place(you, "Chandra Nalaar");
        walker.Counters.Add(CounterType.Loyalty, 6);
        var damage = game.Record<CombatDamageDealtEvent>();
        game.Script(foe).QueueAttackers(new CombatPlan([new AttackerDeclaration(bearer, walker)]));
        await game.RunTurnAsync(foe, turn: 3);

        Assert.Single(damage, hit => ReferenceEquals(hit.SourceCard, bearer) && ReferenceEquals(hit.TargetCard, walker));
        Assert.Equal(18, you.LifeTotal);
        Assert.Equal(2, bearer.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
