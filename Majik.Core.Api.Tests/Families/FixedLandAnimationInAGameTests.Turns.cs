using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Animated lands in whole turns, beside other effects on their types, abilities, power and toughness.</summary>
public sealed partial class FixedLandAnimationInAGameTests
{
    private static TestGame TurnGame() => new(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));

    private static LandCase Expected(string name) => Lands.Single(land => land.Name == name);

    private static async Task Animate(TestGame game, Permanent source)
    {
        await Activate(game, source, Expected(source.Name).Cost);
        await game.ResolveAsync();
    }

    private static bool CanAttack(TestGame game, Permanent source) =>
        CombatDeclarationRules.EligibleAttackers(source.Controller!, game.Players, game.Services.Effects).Contains(source);

    /// <summary>CR 205.1b. "Still a land" keeps the creature types an earlier effect gave. "Construct artifact creature" replaces them.</summary>
    [Fact]
    public async Task EarlierCreatureTypesStayUnlessTheLandBecomesAnArtifactCreature()
    {
        foreach (var expected in Lands)
        {
            using var game = TurnGame();
            var source = (Permanent)game.Place(game.Alice, expected.Name);
            game.Services.Effects.Register(TypeEffects.Animation(source, [CardSubtype.Golem], untilEndOfTurn: false));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(source, 1, 1, untilEndOfTurn: false));
            await Animate(game, source);
            AssertAnimated(game, source, expected);
            CurrentCharacteristics.HasSubtype(source, CardSubtype.Golem).Should().Be(
                !expected.ReplacesTypes || expected.Subtypes.Contains(CardSubtype.Golem), expected.Name);
            await game.RunTurnAsync(game.Alice);
            CurrentCharacteristics.HasSubtype(source, CardSubtype.Golem).Should().BeTrue("the earlier effect has no end");
            CurrentCharacteristics.HasSubtype(source, expected.EveryType ? CardSubtype.Elf : expected.Subtype)
                .Should().Be(expected.Subtype == CardSubtype.Golem && !expected.EveryType);
        }
    }

    /// <summary>CR 302.6. The time the land has been under its controller counts, not how long it has been a creature.</summary>
    [Fact]
    public async Task ALandPlayedThisTurnCannotAttackAndOneHeldSinceTheTurnBeganCan()
    {
        using var game = TurnGame();
        var source = (Permanent)game.Place(game.Alice, "Stirring Wildwood", ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(source))).Should().BeTrue();
        source.Untap();
        await Animate(game, source);
        CanAttack(game, source).Should().BeFalse();

        await game.RunTurnAsync(game.Bob, 2);
        AssertReverted(game, source, Expected(source.Name));
        await game.RunTurnAsync(game.Alice, 3);
        await Animate(game, source);
        CanAttack(game, source).Should().BeTrue();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, source.Abilities.OfType<ManaAbility>().First())))
            .Should().BeTrue();
        CanAttack(game, source).Should().BeFalse("it is tapped (CR 508.1a)");
    }

    /// <summary>CR 514.2. The pump, the animation and the damage end together, so a 5/4 with 3 damage is not a dead 2/1.</summary>
    [Fact]
    public async Task DamageAndPumpEndWithTheAnimation()
    {
        using var game = TurnGame();
        var source = (Permanent)game.Place(game.Alice, "Needle Spires");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        await Animate(game, source);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 3, 3));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(giant, source)]));
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(source)); // no first strike, so it is dealt damage
        await game.RunTurnAsync(game.Alice);
        giant.Zone.Should().Be(ZoneType.Graveyard);
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.MarkedDamage.Should().Be(0);
        AssertReverted(game, source, Expected(source.Name));
        source.Abilities.OfType<IManaAbility>().Should().HaveCount(2);
    }

    /// <summary>CR 704.5f. Counters that take all its toughness kill the land as a creature and never as a land.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task MinusCountersMatterOnlyWhileTheLandIsACreature(int counters, bool survives)
    {
        using var game = TurnGame();
        var source = (Permanent)game.Place(game.Alice, "Shambling Vent");
        CountersService.Add(source, CounterType.MinusOneMinusOne, counters);
        game.CheckStateBasedActions();
        source.Zone.Should().Be(ZoneType.Battlefield, "it has no toughness to lose");
        await Animate(game, source);
        game.CheckStateBasedActions();
        source.Zone.Should().Be(survives ? ZoneType.Battlefield : ZoneType.Graveyard);
        if (!survives) return;

        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((0, 1));
        await game.RunTurnAsync(game.Alice);
        source.Zone.Should().Be(ZoneType.Battlefield);
        AssertReverted(game, source, Expected(source.Name));
        source.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(counters);
    }

    /// <summary>CR 305.7, 613.1d, 613.1f. Blood Moon takes the printed abilities and leaves the animation and what it granted.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BloodMoonTakesThePrintedAbilitiesAndLeavesTheAnimation(bool whilePending)
    {
        using var game = TurnGame();
        var expected = Expected("Celestial Colonnade");
        var source = (Permanent)game.Place(game.Alice, expected.Name);
        await Activate(game, source, expected.Cost);
        if (!whilePending) await game.ResolveAsync();
        var moon = game.Enter(game.Bob, "Blood Moon");
        if (whilePending) await game.ResolveAsync();

        AssertAnimated(game, source, expected);
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Mountain).Should().BeTrue();
        ColorsMade(game, source).Should().Equal("R");
        await game.RunTurnAsync(game.Alice);
        AssertReverted(game, source, expected);
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Mountain).Should().BeTrue();
        source.Abilities.OfType<ActivatedAbility>().Should().BeEmpty("Blood Moon took the ability");

        game.Leave(moon, ZoneType.Graveyard);
        ColorsMade(game, source).Should().BeEquivalentTo("W", "U");
        await Animate(game, source);
        AssertAnimated(game, source, expected);
    }

    /// <summary>CR 613.7. An older loss of abilities takes what is printed and not the keyword granted after it.</summary>
    [Fact]
    public async Task AnOlderLossOfAbilitiesDoesNotReachTheGrantedKeywords()
    {
        using var game = TurnGame();
        var expected = Expected("Hissing Quagmire");
        var source = (Permanent)game.Place(game.Alice, expected.Name);
        game.Enter(game.Bob, "Dress Down");
        await Animate(game, source);
        AssertAnimated(game, source, expected);
        ColorsMade(game, source).Should().BeEmpty("it is a creature, so Dress Down takes its mana ability");
    }

    /// <summary>CR 707.2, 613.1a. A land that became a copy has the printed ability, not the animation of what it copied.</summary>
    [Fact]
    public async Task ALandThatBecomesACopyOfAnAnimatedLandAnimatesItself()
    {
        using var game = TurnGame();
        var expected = Expected("Creeping Tar Pit");
        var source = (Permanent)game.Place(game.Alice, expected.Name);
        var stage = (Permanent)game.Place(game.Bob, "Thespian's Stage");
        await Animate(game, source);
        game.AddMana(game.Bob, "{2}");
        var copyAbility = stage.Abilities.OfType<ActivatedAbility>().Single(ability => ability is not IManaAbility);
        (await game.ActivateAsync(game.Bob, copyAbility, source)).Should().BeTrue();
        await game.ResolveAsync();
        game.Services.Effects.Compute(stage).Name.Should().Be(expected.Name);
        AssertReverted(game, stage, expected);
    }

    /// <summary>A copy of the game made while the activation waits says it cannot carry it and does not run (Majik-Gaming/majik#6068).
    /// The live game and every copy stay as they were.</summary>
    [Theory]
    [InlineData("Creeping Tar Pit")]
    [InlineData("Frostwalk Bastion")]
    [InlineData("Mutavault")]
    [InlineData("Inkmoth Nexus")]
    public async Task AForkOfAPendingActivationIsReportedAndLeavesTheLiveGameAlone(string name)
    {
        using var game = TurnGame();
        var source = (Permanent)game.Place(game.Alice, name);
        await Activate(game, source, Expected(name).Cost);

        var fork = SandboxGame.From(game.Players, new GameRandom(6326), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var issue = fork.State.StackCopyIssues.Should().ContainSingle().Which;
        issue.Reasons.Should().Be(StackCopyReason.UnsupportedActivation);
        issue.EntryId.Should().Be(game.Services.Stack.TopEntryId!.Value);
        Assert.Throws<IncompleteStackCopyException>(() => fork.Driver);

        // The bot's search supplies no stack: the copy says what it left out and plays on with the land as it is.
        var search = SandboxGame.From(game.Players, new GameRandom(6326), _ => new ScriptedAgent { PlainAnswers = true },
            liveTurnState: game.Services.TurnState, cardRepo: game.Services.Cards);
        search.State.IsComplete.Should().BeFalse();

        var copies = new[] { fork, search }.Select(copy => (Permanent)copy.State.CardMap[source.InstanceId]).ToArray();
        await game.ResolveAsync();
        AssertAnimated(game, source, Expected(name));
        foreach (var copy in copies) AnimationState(copy).Should().Be((false, 0, 0, false));

        // The copy's own ability is whole: it animates the copy's land and no other.
        using var scope = search.Driver.Open();
        var land = copies[1];
        AnimationOf(land).Definition.Should().Be(AnimationOf(source).Definition);
    }

    private static string[] ColorsMade(TestGame game, Permanent land) =>
        [.. EffectiveManaAbilities.For(land, game.Services.Effects).Select(ability => ability.ManaGenerated.ToString())];
}
