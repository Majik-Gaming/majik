using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Lands printing the duration after the body: their granted keywords in combat and their other printed lines.</summary>
public sealed partial class FixedLandAnimationInAGameTests
{
    public static TheoryData<string, int> DurationLastLands
    {
        get
        {
            var cases = new TheoryData<string, int>();
            foreach (var name in new[]
            {
                "Blinkmoth Nexus", "Dread Statuary", "Faceless Haven", "Faerie Conclave", "Forbidding Watchtower",
                "Ghitu Encampment", "Inkmoth Nexus", "Mishra's Factory", "Mutavault", "Treetop Village",
            })
            {
                cases.Add(name, 2);
                cases.Add(name, 4);
            }
            return cases;
        }
    }

    private static TestGame Table(int seats) => new(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library),
        carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);

    private static Task AttackBob(TestGame game, params Permanent[] attackers)
    {
        game.Script(game.Alice).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, game.Bob))]));
        return game.RunTurnAsync(game.Alice);
    }

    /// <summary>CR 702.9, 702.20, 702.90: the granted words work in combat, and an attacking creature with vigilance can still tap for mana.</summary>
    [Theory]
    [MemberData(nameof(DurationLastLands))]
    public async Task AnAnimatedLandAttacksWithItsPrintedKeywords(string name, int seats)
    {
        var expected = Expected(name);
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, name);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await Animate(game, source);
        CombatRestrictionGames.Offered(game, bears, source).Should().Be(!expected.Keywords.Contains("Flying"));

        var vigilant = expected.Keywords.Contains("Vigilance");
        var tapped = false;
        if (vigilant)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
            {
                tapped = !source.IsTapped;
                return new PriorityAction.ActivateManaAbility(source, source.Abilities.OfType<ManaAbility>().Single());
            });
        }
        await AttackBob(game, source);

        var infect = expected.Keywords.Contains("Infect");
        game.Bob.LifeTotal.Should().Be(infect ? 20 : 20 - expected.Power);
        game.Bob.PoisonCounters.Should().Be(infect ? expected.Power : 0);
        source.IsTapped.Should().BeTrue("it attacked, or it tapped for mana while attacking");
        tapped.Should().Be(vigilant);
        AssertReverted(game, source, expected);
    }

    /// <summary>CR 702.19: excess damage of the 3/3 goes past a 2/2. CR 702.7: the 2/1 with first strike is not dealt damage.</summary>
    [Theory]
    [InlineData("Treetop Village", 19, 2)]
    [InlineData("Treetop Village", 19, 4)]
    [InlineData("Ghitu Encampment", 20, 2)]
    [InlineData("Ghitu Encampment", 20, 4)]
    public async Task AGrantedCombatKeywordDecidesABlockedFight(string name, int life, int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, name);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await Animate(game, source);
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(bears, source)]));
        await AttackBob(game, source);

        bears.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.LifeTotal.Should().Be(life);
        source.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>The printed pump line of each nexus and factory, on another copy that is a creature only while animated.</summary>
    [Theory]
    [InlineData("Blinkmoth Nexus", 2)]
    [InlineData("Blinkmoth Nexus", 4)]
    [InlineData("Mishra's Factory", 2)]
    [InlineData("Mishra's Factory", 4)]
    public async Task ThePumpLineRaisesAnAnimatedCopy(string name, int seats)
    {
        var expected = Expected(name);
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, name);
        var pumper = (Permanent)game.Place(game.Alice, name);
        await Animate(game, source);
        var pump = pumper.Abilities.OfType<ActivatedAbility>().Where(ability => ability != AnimationOf(pumper)).Should()
            .ContainSingle().Which;
        game.AddMana(game.Alice, name == "Blinkmoth Nexus" ? "{1}" : "{0}");
        (await game.ActivateAsync(game.Alice, pump, source)).Should().BeTrue();
        await game.ResolveAsync();

        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((expected.Power + 1, expected.Toughness + 1));
        pumper.IsTapped.Should().BeTrue();
        await game.RunTurnAsync(game.Alice);
        AssertReverted(game, source, expected);
    }

    /// <summary>CR 508.3a: each land's printed attack trigger beside its animation.</summary>
    [Theory]
    [InlineData("Restless Bivouac", 2)]
    [InlineData("Restless Bivouac", 4)]
    [InlineData("Restless Prairie", 2)]
    [InlineData("Restless Prairie", 4)]
    public async Task TheAttackTriggerOfAnAdmittedLandResolves(string name, int seats)
    {
        var expected = Expected(name);
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, name);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await Animate(game, source);
        var bivouac = name == "Restless Bivouac";
        if (bivouac) game.Script(game.Alice).QueueTargets([source]);
        await AttackBob(game, source, bears);

        // Bivouac: a counter on the land. Prairie: +1/+1 for the other creature.
        game.Bob.LifeTotal.Should().Be(20 - expected.Power - 2 - 1);
        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(bivouac ? 1 : 0);
        AssertReverted(game, source, expected);
    }

    /// <summary>CR 205.3m, 613.4c: "all creature types" counts once for each type, and counters and lords apply after the base size.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandWithAllCreatureTypesIsEachOfThemOnce(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, "Mutavault");
        game.Place(game.Alice, "Goblin King");
        var druid = (Permanent)game.Place(game.Alice, "Elvish Archdruid");
        await Animate(game, source);
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((4, 4));
        CountersService.Add(source, CounterType.PlusOnePlusOne, 1);
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((5, 5));

        (await game.ActAsync(game.Alice,
            new PriorityAction.ActivateManaAbility(druid, druid.Abilities.OfType<ManaAbility>().Single()))).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(2, "the Archdruid and the animated land are the two Elves");
        game.Alice.EmptyManaPool();

        await game.RunTurnAsync(game.Alice);
        AssertReverted(game, source, Expected("Mutavault"));
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Elf).Should().BeFalse();
    }

    /// <summary>CR 400.7: a land that left and returned is a new object and no creature. CR 613.1: losing all abilities later leaves the animation.</summary>
    [Theory]
    [InlineData("Mutavault", 2)]
    [InlineData("Inkmoth Nexus", 4)]
    public async Task AnAnimatedLandKeepsItWithoutAbilitiesAndLosesItWhenItReturns(string name, int seats)
    {
        var expected = Expected(name);
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, name);
        var forest = game.Place(game.Alice, "Forest");
        await Animate(game, source);
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(source));
        CurrentCharacteristics.HasType(source, CardType.Creature).Should().BeTrue();
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((expected.Power, expected.Toughness));

        game.Script(game.Alice).QueueTargets([source, forest]);
        await ScenarioKit.Cast(game, game.Alice, "Ghostly Flicker", "{2}{U}");
        await game.ResolveAsync();
        source.Zone.Should().Be(ZoneType.Battlefield);
        AssertReverted(game, source, expected);
    }

    /// <summary>CR 111.1-2, 110.5b: the token is built from the land's definition and animates like the card.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheMutavaultTokenOfMutableExplorerEntersTappedAndAnimates(int seats)
    {
        using var game = Table(seats);
        game.Enter(game.Alice, "Mutable Explorer");
        await game.ResolveAsync();
        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == "Mutavault");
        token.IsToken.Should().BeTrue();
        token.IsTapped.Should().BeTrue();

        token.Untap();
        await Animate(game, token);
        AssertAnimated(game, token, Expected("Mutavault"));
    }
}
