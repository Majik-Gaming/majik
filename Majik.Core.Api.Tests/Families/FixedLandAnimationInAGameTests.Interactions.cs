using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Animated lands beside the cards that read or change what they are, and the limits of their other printed lines.</summary>
public sealed partial class FixedLandAnimationInAGameTests
{
    private static ActivatedAbility PumpOf(Permanent land) =>
        land.Abilities.OfType<ActivatedAbility>().Single(ability => ability.TargetRequests.Count == 1);

    private static IEnumerable<object> PumpTargets(TestGame game, Permanent pumper) =>
        TargetEvaluator.Candidates(PumpOf(pumper).TargetRequests[0].Spec, game.Context(pumper.Controller!), new TargetChooser(pumper.Controller!));

    /// <summary>CR 205.3m, 603.10a: an animated Mutavault that dies was a Goblin. CR 400.7: the card in the graveyard is a land and no Goblin.</summary>
    [Theory]
    [InlineData("Mutavault", 2)]
    [InlineData("Faceless Haven", 4)]
    public async Task AllCreatureTypesCountWhenTheLandDiesAndNowhereElse(string name, int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Pashalik Mons");
        var source = (Permanent)game.Place(game.Alice, name);
        var inHand = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        await Animate(game, source);
        CurrentCharacteristics.HasSubtype(inHand, CardSubtype.Goblin).Should().BeFalse("only changeling works in every zone (CR 702.73a)");

        game.Script(game.Alice).QueueTargets([game.Bob]);
        CountersService.Add(source, CounterType.MinusOneMinusOne, 5);
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(19, "a Goblin died");
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Goblin).Should().BeFalse();
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeFalse();
    }

    /// <summary>CR 115.1, 205.1b: the pump lines take a creature of the type, the pumping land itself and a land of all types included, and no plain land.</summary>
    [Theory]
    [InlineData("Blinkmoth Nexus", "Inkmoth Nexus", 2)]
    [InlineData("Blinkmoth Nexus", "Mutavault", 4)]
    [InlineData("Mishra's Factory", "Mutavault", 2)]
    [InlineData("Mishra's Factory", "Mishra's Foundry", 4)]
    public async Task ThePumpLinesTakeEveryCreatureOfTheirTypeAndNothingElse(string name, string other, int seats)
    {
        using var game = Table(seats);
        var pumper = (Permanent)game.Place(game.Alice, name);
        var plain = (Permanent)game.Place(game.Alice, name);
        var typed = (Permanent)game.Place(game.Bob, other);
        game.Place(game.Bob, "Grizzly Bears");
        PumpTargets(game, pumper).Should().BeEmpty("none of them is a creature yet");
        await Animate(game, typed);
        PumpTargets(game, pumper).Should().BeEquivalentTo([typed]);
        await Animate(game, pumper);
        PumpTargets(game, pumper).Should().BeEquivalentTo([typed, pumper]).And.NotContain(plain);

        // CR 602.5a, 302.6: it has been here since the turn began, so it may tap to pump itself.
        var expected = Expected(name);
        if (name == "Blinkmoth Nexus") game.AddMana(game.Alice, "{1}");
        (await game.ActivateAsync(game.Alice, PumpOf(pumper), pumper)).Should().BeTrue();
        await game.ResolveAsync();
        pumper.IsTapped.Should().BeTrue();
        (pumper.GetEffectivePower(), pumper.GetEffectiveToughness()).Should().Be((expected.Power + 1, expected.Toughness + 1));
        // CR 613.7: a later "becomes" sets the base again (7b) and the pump still applies after it (7c).
        await Animate(game, pumper);
        (pumper.GetEffectivePower(), pumper.GetEffectiveToughness()).Should().Be((expected.Power + 1, expected.Toughness + 1));
    }

    /// <summary>CR 302.6: a land played this turn and animated can't pay the tap cost.</summary>
    [Fact]
    public async Task AFreshAnimatedFactoryCannotTapToPump()
    {
        using var game = Table(2);
        var factory = (Permanent)game.Place(game.Alice, "Mishra's Factory", ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(factory))).Should().BeTrue();
        await Animate(game, factory);
        (await game.ActivateAsync(game.Alice, PumpOf(factory), factory)).Should().BeFalse();
        factory.IsTapped.Should().BeFalse();
    }

    /// <summary>CR 107.4h: {S} takes mana from snow sources only.</summary>
    [Theory]
    [InlineData("Island", false)]
    [InlineData("Snow-Covered Island", true)]
    public async Task FacelessHavenIsPaidWithSnowManaOnly(string land, bool paid)
    {
        using var game = Table(2);
        var haven = (Permanent)game.Place(game.Alice, "Faceless Haven");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, land);
        haven.Tap();
        (await game.ActivateAsync(game.Alice, AnimationOf(haven))).Should().Be(paid);
        await game.ResolveAsync();
        CurrentCharacteristics.HasType(haven, CardType.Creature).Should().Be(paid);
    }

    /// <summary>CR 305.7: Blood Moon leaves an animation that began before it, and the land that lost its abilities can't begin one.</summary>
    [Theory]
    [InlineData("Mutavault", 2)]
    [InlineData("Mishra's Factory", 4)]
    [InlineData("Inkmoth Nexus", 2)]
    [InlineData("Treetop Village", 4)]
    [InlineData("Restless Prairie", 2)]
    public async Task BloodMoonLeavesADurationLastAnimation(string name, int seats)
    {
        using var game = Table(seats);
        var expected = Expected(name);
        var source = (Permanent)game.Place(game.Alice, name);
        await Animate(game, source);
        game.Enter(game.Bob, "Blood Moon");
        AssertAnimated(game, source, expected);
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Mountain).Should().BeTrue();
        ColorsMade(game, source).Should().Equal("R");
        source.Abilities.OfType<ActivatedAbility>().Where(ability => ability is not IManaAbility).Should().BeEmpty();
        await game.RunTurnAsync(game.Alice);
        AssertReverted(game, source, expected);
    }

    /// <summary>CR 508.3a, 611.2c, 613.4c: Prairie's attack raises the other creatures of its controller that are there, once, until cleanup.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PrairieRaisesOnlyItsControllersOtherCreatures(int seats)
    {
        using var game = Table(seats);
        var prairie = (Permanent)game.Place(game.Alice, "Restless Prairie");
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await Animate(game, prairie);
        (int, int)[] seen = [];
        (int, int) late = default;
        game.Script(game.Alice).QueuePriorityAt(StateMachine.StepStateType.DeclareBlockers, _ =>
        {
            var newcomer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
            seen = [.. new[] { prairie, mine, theirs }.Select(p => (p.GetEffectivePower(), p.GetEffectiveToughness()))];
            late = (newcomer.GetEffectivePower(), newcomer.GetEffectiveToughness());
            return PriorityAction.Pass;
        });
        await AttackBob(game, prairie);
        seen.Should().Equal((3, 3), (3, 3), (2, 2));
        late.Should().Be((2, 2), "the set was fixed when the trigger resolved");
        game.Bob.LifeTotal.Should().Be(17);
        (mine.GetEffectivePower(), mine.GetEffectiveToughness()).Should().Be((2, 2));
    }

    /// <summary>CR 115.1b: Bivouac's trigger targets a creature its controller controls. The counter stays, and counts when the land is a creature again.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BivouacsCounterStaysOnTheLand(int seats)
    {
        using var game = Table(seats);
        var bivouac = (Permanent)game.Place(game.Alice, "Restless Bivouac");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await Animate(game, bivouac);
        game.Script(game.Alice).QueueTargets([bivouac]);
        await AttackBob(game, bivouac);
        theirs.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        bivouac.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        game.Bob.LifeTotal.Should().Be(17);
        AssertReverted(game, bivouac, Expected(bivouac.Name));
        bivouac.Untap();
        await Animate(game, bivouac);
        (bivouac.GetEffectivePower(), bivouac.GetEffectiveToughness()).Should().Be((3, 3));
    }

    /// <summary>CR 702.90c, 120.3d: infect damage to a creature is -1/-1 counters, which stay after the turn.</summary>
    [Fact]
    public async Task InkmothDealsInfectDamageToAFlyingBlocker()
    {
        using var game = Table(2);
        var inkmoth = (Permanent)game.Place(game.Alice, "Inkmoth Nexus");
        var angel = (Permanent)game.Place(game.Bob, "Serra Angel");
        await Animate(game, inkmoth);
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(angel, inkmoth)]));
        await AttackBob(game, inkmoth);
        inkmoth.Zone.Should().Be(ZoneType.Graveyard);
        angel.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
        angel.MarkedDamage.Should().Be(0);
        game.Bob.PoisonCounters.Should().Be(0);
    }
}
