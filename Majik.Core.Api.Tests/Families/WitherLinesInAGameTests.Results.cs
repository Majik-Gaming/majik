using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What Wither changes about damage and what it leaves alone (CR 120.3, 510.4, 702.80).</summary>
public sealed partial class WitherLinesInAGameTests
{
    /// <summary>CR 510.4, 613.1f: each damage step reads the abilities the source has as that step deals damage.</summary>
    [Theory]
    [InlineData("Harvest Gwyllion", null, 4, 0)]
    [InlineData("Harvest Gwyllion", "loses", 2, 2)]
    [InlineData("Grizzly Bears", "gains", 2, 2)]
    public async Task EachDamageStepReadsWitherAnew(string name, string? between, int counters, int marks)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var target = (Permanent)game.Place(game.Bob, "Hover Barrier");
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Double strike"));
        var hits = new List<(bool First, int Amount, int Counters, int Marks)>();
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(e =>
        {
            if (e.Source == source)
                hits.Add((e.IsFirstStrike, e.Amount, target.Counters.Count(CounterType.MinusOneMinusOne), target.MarkedDamage));
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            hits.Should().ContainSingle("only the first damage step has been played").Which.First.Should().BeTrue();
            if (between == "loses") game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(source, "Wither"));
            if (between == "gains") game.Services.Effects.Register(AbilityEffects.Grant(source, "Wither"));
            return PriorityAction.Pass;
        });

        await KeywordLines.Fight(game, game.Alice, [source], (target, source));

        hits.Should().HaveCount(2).And.OnlyContain(h => h.Amount == 2);
        (hits[1].First, hits[1].Counters, hits[1].Marks).Should().Be((false, counters, marks));
        target.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 702.2b, 702.12b, 704.5f: deathtouch still destroys a creature whose damage became counters.
    /// Indestructible stops that, and does not stop toughness 0.</summary>
    [Theory]
    [InlineData("Hover Barrier", null, null, ZoneType.Battlefield)]
    [InlineData("Hover Barrier", "Deathtouch", null, ZoneType.Graveyard)]
    [InlineData("Hover Barrier", "Deathtouch", "Indestructible", ZoneType.Battlefield)]
    [InlineData("Grizzly Bears", null, "Indestructible", ZoneType.Graveyard)]
    public async Task DeathtouchAndIndestructibleApplyToDamageDealtAsCounters(
        string blocker, string? sourceHas, string? targetHas, ZoneType expected)
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Harvest Gwyllion");
        var target = (Permanent)game.Place(game.Bob, blocker);
        if (sourceHas is not null) game.Services.Effects.Register(AbilityEffects.Grant(source, sourceHas));
        if (targetHas is not null) game.Services.Effects.Register(AbilityEffects.Grant(target, targetHas));

        var combat = await KeywordLines.Fight(game, game.Alice, [source], (target, source));

        combat.DealtBy(source, target).Should().Be(2);
        target.Zone.Should().Be(expected);
        if (expected == ZoneType.Battlefield) target.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(2);
    }

    /// <summary>CR 120.3c: damage to a planeswalker removes loyalty counters, and Wither changes nothing about it.</summary>
    [Fact]
    public async Task DamageToAPlaneswalkerRemovesLoyaltyAndPlacesNoMinusCounters()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Harvest Gwyllion");
        var walker = game.Place(game.Bob, new Planeswalker("Walker", "{3}", 4));
        var placements = game.Record<CounterAddedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, walker)]));

        await game.RunTurnAsync(game.Alice);

        walker.Counters.Count(CounterType.Loyalty).Should().Be(2);
        walker.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(0);
        placements.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(20);
    }

    /// <summary>CR 702.80b, 702.80c: a printed Wither counts for a source that has left the battlefield.
    /// (Granted or removed abilities of a departed source are #5301.)</summary>
    [Fact]
    public void ADepartedSourceStillDealsItsDamageAsCounters()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, "Harvest Gwyllion");
        var target = (Permanent)game.Place(game.Bob, "Hover Barrier");
        ScenarioKit.Leave(game, source);
        source.Zone.Should().Be(ZoneType.Graveyard);
        using (game.Game.EnterScope())
            DamageFunnel.Deal(target, 2, source).Should().Be(2);

        target.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(2);
        target.MarkedDamage.Should().Be(0);
    }

    /// <summary>The two lines of Kulrath Knight together: the creature it damaged has counters on it, so it can neither
    /// block nor attack (CR 508.1c, 509.1b) until the Knight leaves.</summary>
    [Fact]
    public async Task ACreatureKulrathKnightDamagedCanNeitherAttackNorBlockWhileTheKnightRemains()
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, "Kulrath Knight");
        var air = (Permanent)game.Place(game.Bob, "Air Elemental");
        var first = await KeywordLines.Fight(game, game.Alice, [knight], (air, knight));
        first.Blocked(air, knight).Should().BeTrue();
        air.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(3);
        knight.Zone.Should().Be(ZoneType.Graveyard, "the 4/4 killed the 3/3");
        game.Services.Effects.HasRestriction(air, CombatRestriction.CannotAttack).Should().BeFalse();

        var second = (Permanent)game.Place(game.Alice, "Kulrath Knight");
        game.Services.Effects.HasRestriction(air, CombatRestriction.CannotBlock).Should().BeTrue();
        (await KeywordLines.Fight(game, game.Bob, [air])).Attacked(air).Should().BeFalse();

        ScenarioKit.Leave(game, second);
        (await KeywordLines.Fight(game, game.Bob, [air])).Attacked(air).Should().BeTrue();
    }
}
