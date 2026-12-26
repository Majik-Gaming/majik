using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedArtifactAnimationInAGameTests
{
    private const string AnimationFamilyId = "line." + ArtifactAnimationFamily.FamilyName;
    private const string CombatFamilyId = "line." + CombatRestrictionThisTurnFamily.FamilyName;
    private const string AnimationPartition = CombatRestrictionThisTurnFamily.AnimationPartition;

    public static TheoryData<string> PlainReadings => new(new ArtifactAnimationProof().PrintedReadings.Select(read => read.Parameters));

    [Theory]
    [MemberData(nameof(PlainReadings))]
    [ProvesFamily(AnimationFamilyId, Scenario.Baseline)]
    public Task EveryPlainReadingWorksInTheTypedFixture(string parameters) =>
        ProofRunner.For(new ArtifactAnimationProof()).Baseline(new LineReading(ArtifactAnimationFamily.FamilyName, parameters));

    [Fact]
    [ProvesFamily(AnimationFamilyId, Scenario.ControlChange)]
    [ProvesFamily(CombatFamilyId, Scenario.ControlChange, Partition = AnimationPartition)]
    public Task AnimationsUnderAnotherController() => PlayUnder(Variant.ControlChange);

    [Fact]
    [ProvesFamily(AnimationFamilyId, Scenario.ThreeSeats)]
    [ProvesFamily(CombatFamilyId, Scenario.ThreeSeats, Partition = AnimationPartition)]
    public Task AnimationsAtThreeSeats() => PlayUnder(Variant.ThreeSeats);

    [Fact]
    [ProvesFamily(AnimationFamilyId, Scenario.Copy)]
    [ProvesFamily(CombatFamilyId, Scenario.Copy, Partition = AnimationPartition)]
    public Task AnimationsOnCopiesOfTheSource() => PlayUnder(Variant.Copy);

    private static async Task PlayUnder(Variant variant)
    {
        foreach (var expected in Animations)
        {
            using var game = Table.New(variant, ScenarioKit.Library);
            var table = Table.Of(game);
            var source = table.Put(expected.Name);
            await Animate(game, source, expected.Cost);
            await game.ResolveAsync();
            AssertAnimated(game, source, expected);
            source.Controller.Should().Be(table.You);
            if (expected.Name == "Dimir Keyrune")
            {
                var blocker = (Permanent)game.Place(table.Foe, "Grizzly Bears");
                CombatRestrictionGames.Offered(game, blocker, source).Should().BeFalse();
            }
            table.Bystanders.Should().OnlyContain(seat => seat.LifeTotal == 20 && seat.ManaPool.IsEmpty);
        }
    }

    [Theory]
    [InlineData("Thunder Totem")]
    [InlineData("Dimir Keyrune")]
    [ProvesFamily(AnimationFamilyId, Scenario.LastKnownInformation)]
    [ProvesFamily(CombatFamilyId, Scenario.LastKnownInformation, Partition = AnimationPartition)]
    public async Task ASourceThatBlinksOnTheStackIsANewObject(string name)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var forest = game.Place(game.Alice, "Forest");
        var expected = Expected(name);
        var old = source.Ref;
        await Animate(game, source, expected.Cost);
        var flicker = game.Place(game.Alice, "Ghostly Flicker", ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{U}");
        game.Script(game.Alice).QueueTargets([source, forest]);
        (await game.CastAsync(game.Alice, flicker)).Should().BeTrue();
        game.Services.Stack.Count.Should().Be(2);
        await game.ResolveAsync();

        source.Ref.Should().NotBe(old);
        source.Zone.Should().Be(ZoneType.Battlefield);
        AssertReverted(game, source, expected.Keywords);
        source.Abilities.OfType<IManaAbility>().Should().HaveCount(expected.Mana.Length);
    }

    [Fact]
    public async Task ASecondAnimationReplacesCreatureTypesAndBaseStatsButKeepsTheOtherTypes()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, "Thunder Totem");
        var effects = game.Services.Effects;
        effects.Register(TypeEffects.AddType(source, CardType.Enchantment));
        effects.Register(TypeEffects.AddSubtype(source, CardSubtype.Equipment));
        effects.Register(TypeEffects.Animation(source, [CardSubtype.Golem], ["Trample"]));
        effects.Register(ColorEffects.BecomesColors(source, [ManaColor.Green]));
        effects.Register(PtEffects.AnimatedBasePt(source, 5, 5));
        CountersService.Add(source, CounterType.PlusOnePlusOne, 1);
        CurrentCharacteristics.HasSubtype(source, CardSubtype.Golem).Should().BeTrue();

        for (var i = 0; i < 2; i++)
        {
            await Animate(game, source, "{1}{W}{W}");
            await game.ResolveAsync();
            CurrentCharacteristics.HasType(source, CardType.Enchantment).Should().BeTrue();
            CurrentCharacteristics.HasSubtype(source, CardSubtype.Equipment).Should().BeTrue();
            CurrentCharacteristics.HasSubtype(source, CardSubtype.Golem).Should().BeFalse();
            CurrentCharacteristics.HasSubtype(source, CardSubtype.Spirit).Should().BeTrue();
            effects.EffectiveColors(source).Should().BeEquivalentTo([ManaColor.White]);
            (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((3, 3));
            foreach (var keyword in new[] { "Trample", "Flying", "First strike" })
                source.HasEffectiveKeyword(keyword).Should().BeTrue();
        }

        effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(source));
        source.HasEffectiveKeyword("Flying").Should().BeFalse();
        source.HasEffectiveKeyword("First strike").Should().BeFalse();
        (source.GetEffectivePower(), source.GetEffectiveToughness()).Should().Be((3, 3));

        await game.RunTurnAsync(game.Alice);
        AssertReverted(game, source, ["Flying", "First strike", "Trample"]);
        CurrentCharacteristics.HasType(source, CardType.Enchantment).Should().BeTrue();
        source.Abilities.OfType<IManaAbility>().Should().ContainSingle();
    }

    [Fact]
    public async Task AnAnimationWithoutColorPreservesAnExistingColorAndHexproofAllowsFriendlyTargets()
    {
        using var game = new TestGame();
        var fountain = (Permanent)game.Place(game.Alice, "Fountain of Ichor");
        game.Services.Effects.Register(ColorEffects.BecomesColors(fountain, [ManaColor.Red]));
        await Animate(game, fountain, "{3}");
        await game.ResolveAsync();
        game.Services.Effects.EffectiveColors(fountain).Should().BeEquivalentTo([ManaColor.Red]);

        var simic = (Permanent)game.Place(game.Alice, "Simic Keyrune");
        await Animate(game, simic, "{G}{U}");
        await game.ResolveAsync();
        Targetability.CanTarget(simic, game.Alice, null).Should().BeTrue();
        Targetability.CanTarget(simic, game.Bob, null).Should().BeFalse();
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(simic));
        Targetability.CanTarget(simic, game.Bob, null).Should().BeTrue();
    }

    [Fact]
    public async Task KeyruneRemainsUnblockableAcrossTwoCombatsUnderCompetingDefenders()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library),
            new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, "Dimir Keyrune");
        source.ClearSummoningSickness();
        var bobBlocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var carolBlocker = (Permanent)game.Place(game.Carol, "Hill Giant");
        await Animate(game, source, "{U}{B}");
        await game.ResolveAsync();
        game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(source));
        CombatRestrictionGames.Offered(game, bobBlocker, source).Should().BeFalse();
        CombatRestrictionGames.Offered(game, carolBlocker, source).Should().BeFalse();

        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(source, "Vigilance"));
        game.Services.Effects.Register(RuleEffects.BlockEachAttackerThisTurn(bobBlocker));
        game.Services.Effects.Register(RuleEffects.BlockEachAttackerThisTurn(carolBlocker));
        game.Place(game.Alice, "Marauding Mako");
        foreach (var _ in Enumerable.Range(0, 8)) game.Place(game.Alice, "Forest", ZoneType.Hand);
        var steps = game.Record<StepStartedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Carol)]));
        using (game.Game.EnterScope()) AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
        await game.RunTurnAsync(game.Alice);
        game.Bob.LifeTotal.Should().Be(18);
        game.Carol.LifeTotal.Should().Be(18);
        game.Players[3].LifeTotal.Should().Be(20);
        AssertReverted(game, source, []);
        steps.Count(step => step.StepType == StepStateType.Cleanup).Should().BeGreaterThan(1,
            "discarding to hand size triggered Marauding Mako");
        game.SetTurn(game.Bob, turn: 3);
        game.Services.Effects.Register(TypeEffects.Animation(source, []));
        CombatRestrictionGames.Offered(game, bobBlocker, source).Should().BeTrue("the old restriction expired");
    }

    [Theory]
    [InlineData("{X}: This artifact becomes a 2/2 artifact creature until end of turn.")]
    [InlineData("{2}: This artifact becomes a X/X artifact creature until end of turn.")]
    [InlineData("{2}: This artifact becomes a 2/2 artifact creature with flying and \"This creature has haste\" until end of turn.")]
    [InlineData("{2}: This artifact becomes a 2/2 artifact creature with melee until end of turn.")]
    [InlineData("{2}: This artifact becomes a 2/2 artifact creature with protection from red until end of turn.")]
    [InlineData("{2}: This artifact becomes a 2/2 artifact creature until end of combat.")]
    [InlineData("{2}: This artifact becomes a 2/2 artifact creature until end of turn. Draw a card.")]
    [InlineData("{2}: This artifact becomes a 2/2 artifact creature until end of turn and can't be blocked this turn. Draw a card.")]
    [InlineData("LEVEL 1+\n{2}: This artifact becomes a 2/2 artifact creature until end of turn.")]
    public void NearMissesDoNotReadPartOfTheParagraph(string text)
    {
        var card = new CardEntity { Name = "Animation fixture", TypeLine = "Artifact", Layout = "normal", OracleText = text };
        foreach (var line in PrintedLines.Of(card))
        {
            Plain.Read(card, line.RecordText).Should().BeNull();
            Combat.Read(card, line.RecordText).Should().BeNull();
        }
    }

    private static async Task Animate(TestGame game, Permanent source, string cost)
    {
        game.AddMana(source.Controller!, cost);
        (await game.ActivateAsync(source.Controller!, AnimationOf(source))).Should().BeTrue();
    }
}
