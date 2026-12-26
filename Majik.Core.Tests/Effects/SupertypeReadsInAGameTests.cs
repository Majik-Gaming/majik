using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Tests.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// CR 613.1d, 613.6 — supertypes are settled by layer 4, so a static ability that reads one inside the layer pass
/// ("legendary creatures get +1/+1", "as long as you control a snow land") is answered by the type layers, without
/// running the pass it is part of again. Every case also asks for no contained fault.
/// </summary>
public sealed class SupertypeReadsInAGameTests : IDisposable
{
    private readonly TestGame _game = new(carol: new());
    private readonly FaultCollector _faults = EngineDiagnostics.Collect();

    private ContinuousEffectsService Effects => _game.Services.Effects;
    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    public void Dispose()
    {
        _faults.Faults.Should().BeEmpty();
        LayerShadow.Compare(_game.Game).Should().BeEmpty("the layer engine's view gives the game's answer");
        _faults.Dispose();
        _game.Dispose();
    }

    private Creature Bear(Player owner, bool legendary = false, string name = "Bear") =>
        _game.Place(owner, new Creature(name, "1G", 2, 2,
            supertypes: legendary ? [CardSupertype.Legendary] : null));

    private Permanent Source() => (Permanent)_game.Place(Alice, "Wastes");

    private DefinedStaticEffect Register(Selector affects, Layer layer, Permanent source, params LayerPart[] parts)
    {
        var effect = new DefinedStaticEffect(ContinuousEffectDef.Of(affects, parts), layer, source);
        Effects.Register(effect);
        return effect;
    }

    // "Legendary creatures get +1/+1".
    private void LegendaryBonus(Permanent? source = null) => Register(
        Selector.Permanents(ObjectFilter.Is(CardSupertype.Legendary) & ObjectFilter.Is(CardType.Creature)),
        Layer.PT_Modify, source ?? Source(), new LayerPart.PtModify(new PtFormula(1, 1)));

    private void MadeLegendary(Permanent target) =>
        Effects.Register(TypeEffects.GrantSupertype(target, CardSupertype.Legendary));

    private void MadeNonlegendary(Permanent target) =>
        Effects.Register(TypeEffects.RemoveSupertype(target, CardSupertype.Legendary));

    private static void Is(Creature creature, int size) =>
        (creature.Power, creature.Toughness).Should().Be((size, size), "of {0}", creature.Name);

    [Fact]
    public void Rule613_4c_ALegendaryCreature_GetsTheLegendaryBonusItself()
    {
        var legend = Bear(Alice, legendary: true);
        LegendaryBonus();

        Is(legend, 3);
    }

    [Fact]
    public void Rule611_3a_OnlyLegendaryCreaturesGetTheBonus_IncludingTheSourceItself()
    {
        var first = Bear(Alice, legendary: true, name: "First");
        var second = Bear(Bob, legendary: true, name: "Second");
        var plain = Bear(Alice, name: "Plain");
        LegendaryBonus(first);

        Is(first, 3);
        Is(second, 3);
        Is(plain, 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule613_1d_ACreatureMadeLegendary_GetsTheBonusInEitherOrder(bool madeFirst)
    {
        var bear = Bear(Alice);
        if (madeFirst) MadeLegendary(bear);
        LegendaryBonus();
        if (!madeFirst) MadeLegendary(bear);

        Is(bear, 3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule613_1d_ACreatureThatStopsBeingLegendary_GetsNoBonus(bool removedFirst)
    {
        var legend = Bear(Alice, legendary: true);
        if (removedFirst) MadeNonlegendary(legend);
        LegendaryBonus();
        if (!removedFirst) MadeNonlegendary(legend);

        Is(legend, 2);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    public void Rule613_7_TheLaterTimestampDecidesWhetherItIsLegendary(bool removedLast, int size)
    {
        var bear = Bear(Alice);
        LegendaryBonus();
        // Two created effects: a static grant would take its source's timestamp (CR 613.7a).
        void Add() => Effects.Register(TypeEffects.AddSupertype(bear, CardSupertype.Legendary));
        if (removedLast)
        {
            Add();
            MadeNonlegendary(bear);
        }
        else
        {
            MadeNonlegendary(bear);
            Add();
        }

        Is(bear, size);
    }

    [Fact]
    public void Rule611_3b_TheBonusEndsWhenTheSourceOfTheSupertypeLeaves()
    {
        var bear = Bear(Alice);
        var crown = Source();
        LegendaryBonus();
        Effects.Register(TypeEffects.GrantSupertype(crown,
            Selector.Permanents(ObjectFilter.Is(CardType.Creature)), CardSupertype.Legendary));
        Is(bear, 3);

        _game.Leave(crown, ZoneType.Graveyard);

        Is(bear, 2);
    }

    private Creature WithSnowLandBonus()
    {
        var bear = Bear(Alice);
        Register(Selector.SourceMatching(ObjectFilter.YouControlA(
                ObjectFilter.Is(CardSupertype.Snow) & ObjectFilter.Is(CardType.Land))),
            Layer.PT_Modify, bear, new LayerPart.PtModify(new PtFormula(2, 2)));
        return bear;
    }

    private Land SnowLand(Player owner) =>
        _game.Place(owner, new Land("Snow-Covered Forest", [CardSupertype.Snow]));

    [Fact]
    public void Rule611_3a_AsLongAsYouControlASnowLand_FollowsYourBoardOnly()
    {
        var bear = WithSnowLandBonus();
        var land = SnowLand(Alice);
        Is(bear, 4);

        _game.Leave(land, ZoneType.Graveyard);
        Is(bear, 2);

        SnowLand(Bob);
        Is(bear, 2);
    }

    [Fact]
    public void Rule205_4_ALandMadeSnow_TurnsTheConditionOnUntilItStops()
    {
        var bear = WithSnowLandBonus();
        var forest = (Permanent)_game.Place(Alice, "Forest");
        Is(bear, 2);

        var snow = TypeEffects.GrantSupertype(forest, CardSupertype.Snow);
        Effects.Register(snow);
        Is(bear, 4);

        Effects.Unregister(snow);
        Is(bear, 2);
    }

    [Fact]
    public void Rule305_7_BloodMoonLeavesASnowLandSnow()
    {
        var bear = WithSnowLandBonus();
        var land = _game.Place(Alice, new Land("Snow Dual", [CardSupertype.Snow]));
        _game.Enter(Bob, "Blood Moon");

        CurrentCharacteristics.HasSubtype(land, CardSubtype.Mountain).Should().BeTrue();
        Is(bear, 4);
    }

    [Fact]
    public void Rule707_9b_ACopyThatIsNotLegendary_GetsNoBonus_AndTheOriginalKeepsIt()
    {
        var legend = Bear(Alice, legendary: true, name: "Legend");
        var mimic = Bear(Alice, name: "Mimic");
        LegendaryBonus();

        CopyEffects.RegisterCopy(Effects, mimic, legend,
            except: new CopyExceptions(RemoveSupertypes: [CardSupertype.Legendary]));

        Is(mimic, 2);
        Is(legend, 3);
    }

    [Fact]
    public async Task Rule707_2_ACopyOfALegendaryCreature_HasTheBonusUntilEndOfTurn()
    {
        var legend = Bear(Bob, legendary: true, name: "Legend");
        var mimic = Bear(Alice, name: "Mimic");
        LegendaryBonus();

        CopyEffects.RegisterCopy(Effects, mimic, legend, expiresAtEndOfTurn: true);
        Is(mimic, 3);

        _game.Place(Alice, "Wastes", ZoneType.Library);
        await _game.RunTurnAsync(Alice);
        Is(mimic, 2);
    }

    [Fact]
    public void Rule708_2a_AFaceDownLegendHasNoBonusUntilTurnedFaceUp()
    {
        var legend = Bear(Alice, legendary: true);
        LegendaryBonus();

        legend.MarkFaceDown();
        Is(legend, 2);

        legend.TurnFaceUp();
        Is(legend, 3);
    }

    [Fact]
    public void Rule613_1d_AnAnimatedArtifactMadeLegendary_GetsTheBonus()
    {
        var relic = _game.Place(Alice, new Artifact("Relic", "1"));
        var source = Source();
        LegendaryBonus(source);
        Register(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), Layer.Type, source,
            new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
            new LayerPart.PtSet(new PtFormula(2, 2)));
        MadeLegendary((Permanent)relic);

        var values = Effects.Compute((Permanent)relic).Should().BeOfType<CreatureCharacteristics>().Subject;
        (values.Power, values.Toughness).Should().Be((3, 3));
    }

    [Fact]
    public void Rule613_8_AnotherLegendaryCreature_IsReadForEachOfTwo()
    {
        var first = Bear(Alice, legendary: true, name: "First");
        var second = Bear(Alice, legendary: true, name: "Second");
        foreach (var bear in new[] { first, second })
            Register(Selector.SourceMatching(ObjectFilter.YouControlA(
                    ObjectFilter.Is(CardSupertype.Legendary) & ObjectFilter.Other)),
                Layer.PT_Modify, bear, new LayerPart.PtModify(new PtFormula(1, 1)));
        Is(first, 3);
        Is(second, 3);

        MadeNonlegendary(second);

        Is(first, 2);
        Is(second, 3);
    }

    [Fact]
    public void Rule613_1f_LegendaryCreaturesYouControlHaveAnAbility_OnceAndOnlyWhileLegendary()
    {
        var bear = Bear(Alice);
        Register(Selector.Permanents(ObjectFilter.Is(CardSupertype.Legendary) & ObjectFilter.YouControl),
            Layer.Abilities, Source(), new LayerPart.Abilities(AbilityChange.AddKeywords(["Flying"])));
        bear.HasEffectiveKeyword("Flying").Should().BeFalse();

        var crown = TypeEffects.GrantSupertype(bear, CardSupertype.Legendary);
        Effects.Register(crown);
        Effects.Compute(bear).Keywords.InstancesOf("Flying").Should().Be(1);

        Effects.Unregister(crown);
        bear.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Fact]
    public void Rule400_7_ACreatureThatLeavesAndReturnsIsANewObjectWithoutTheGrant()
    {
        var bear = Bear(Alice);
        LegendaryBonus();
        MadeLegendary(bear);
        Is(bear, 3);

        _game.Leave(bear, ZoneType.Exile);
        _game.Services.Zones.MoveCard(bear, ZoneType.Exile, ZoneType.Battlefield, Alice);

        Is(bear, 2);
    }

    [Fact]
    public void Rule603_10a_ACreatureThatDies_IsRememberedAsLegendaryWithTheBonus()
    {
        var bear = Bear(Alice);
        LegendaryBonus();
        MadeLegendary(bear);

        var was = bear.Ref;

        _game.Leave(bear, ZoneType.Graveyard);

        var left = _game.Game.LastKnown(was)!;
        (left.Power, left.Toughness).Should().Be((3, 3));
        left.DamageCharacteristics!.Value.Supertypes.Should().Contain(CardSupertype.Legendary);
    }

    [Fact]
    public async Task Rule109_5_TheControllersBoardIsAsked_AsControlChangesAndAPlayerConcedes()
    {
        var bear = WithSnowLandBonus();
        var land = SnowLand(Alice);
        var theirs = Bear(Carol, legendary: true, name: "Theirs");
        LegendaryBonus();
        Is(bear, 4);

        Effects.Register(ControlEffects.Gain(bear, Bob));
        Is(bear, 2);

        Effects.Register(ControlEffects.Gain((Permanent)land, Bob));
        Is(bear, 4);
        Is(theirs, 3);

        var conceded = _game.Game.ConcedeWhenNextChecked(Carol);
        await _game.ResolveAsync();
        await conceded;

        Is(bear, 4);
    }

    // Reads a supertype of another permanent from inside its own pass, as a selector does.
    private sealed class ReadsSupertypes(Permanent reader, Permanent target) : ContinuousEffect
    {
        public List<string> Read { get; } = [];

        public override Layer Layer => Layer.PT_Modify;

        public override bool AppliesTo(Creature creature)
        {
            if (ReferenceEquals(creature, reader))
                Read.Add(string.Join(",", target.ActiveEffects!.EffectiveSupertypes(target).Order()));
            return false;
        }

        public override void Apply(CreatureCharacteristics chars) { }
    }

    public enum Route { FullResult, CachedTypeLine, LiveTypeLayer, TypesPass }

    [Theory]
    [InlineData(Route.FullResult)]
    [InlineData(Route.CachedTypeLine)]
    [InlineData(Route.LiveTypeLayer)]
    [InlineData(Route.TypesPass)]
    public void Rule613_1_EveryTypeLineRoute_GivesTheSupertypesOfTheFullPass(Route route)
    {
        var target = Bear(Alice, name: "Target");
        var reader = Bear(Alice, name: "Reader");
        var probe = new ReadsSupertypes(reader, target);
        Effects.Register(probe);
        MadeLegendary(target);
        if (route == Route.LiveTypeLayer)
            Register(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), Layer.Type, Source(),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
                new LayerPart.PtSet(new PtFormula(2, 2)));

        Effects.BumpGeneration();
        if (route == Route.FullResult) Effects.Compute((Permanent)target);
        if (route == Route.CachedTypeLine) Effects.EffectiveTypes(target);
        Effects.Compute((Permanent)reader);

        probe.Read.Should().NotBeEmpty().And.OnlyContain(read => read == "Legendary");
        Effects.Compute((Permanent)target).Supertypes.Should().Equal(CardSupertype.Legendary);
    }

    /// <summary>Outside a pass the full result is computed and kept: a types pass first would be a second pass.</summary>
    [Fact]
    public void ASupertypeReadOutsideAPass_RunsNoTypesPassOfItsOwn()
    {
        var bear = Bear(Alice);
        MadeLegendary(bear);
        Effects.BumpGeneration();
        var before = Effects.TypesPasses;

        bear.GetEffectiveSupertypes().Should().Equal(CardSupertype.Legendary);
        Effects.Compute((Permanent)bear);

        Effects.TypesPasses.Should().Be(before);
    }

    [Fact]
    public void Rule613_1d_WildNacatlsReadTheirLandsWithoutAFullPassOfThem()
    {
        var cats = Enumerable.Range(0, 3).Select(_ => (Creature)_game.Place(Alice, "Wild Nacatl")).ToList();
        var mountain = (Permanent)_game.Place(Alice, "Mountain");
        _game.Place(Alice, "Plains");
        void Each(int size)
        {
            foreach (var cat in cats)
            {
                Effects.BumpGeneration();
                Is(cat, size);
            }
        }
        var before = Effects.NestedFullPasses;

        Each(3);
        Effects.Register(TypeEffects.SetLandTypes(Source(), Selector.Permanents(ObjectFilter.Is(CardSubtype.Mountain)),
            [CardSubtype.Forest]));
        CurrentCharacteristics.HasSubtype(mountain, CardSubtype.Mountain).Should().BeFalse();
        Each(2);

        Effects.NestedFullPasses.Should().Be(before);
    }

    [Fact]
    public void ACopyOfTheGameChangesItsOwnSupertypes_AndNotTheGames()
    {
        var legend = Bear(Alice, legendary: true);
        LegendaryBonus();
        Is(legend, 3);

        using (var copy = new GameCopy(_game))
        {
            var there = copy.Of(legend);
            copy.Game.Services.Effects.Register(TypeEffects.RemoveSupertype(there, CardSupertype.Legendary));
            Is(there, 2);
        }

        using (_game.Game.EnterScope()) Is(legend, 3);
    }
}
