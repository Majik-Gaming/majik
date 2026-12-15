using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// #5915 — the static ability of a definition card (<see cref="AbilityDef.Static"/>, CR 604.1, 611.3a) and the equip
/// definition form (CR 702.6a). Each fixture is built by the one path (<see cref="DefinitionBuild.Build(CardDefinition, Player)"/>)
/// and played in a game.
/// </summary>
public class DefinitionStaticAbilityTests
{
    private readonly TestGame _game = new();
    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;

    private static AbilityDef.Static Gets(Selector affected, int power, int toughness, params LayerPart[] also) =>
        new(ContinuousEffectDef.Of(affected, [new LayerPart.PtModify(PtFormula.Of(power, toughness)), .. also]));

    private static CardDefinition Blade(int power = 2, int toughness = 1, string name = "Fixture Blade") =>
        CardDefinition.Artifact(name, "{2}")
            .WithSubtypes(CardSubtype.Equipment)
            .WithAbility(Gets(Selector.AttachedTo, power, toughness))
            .WithAbility(new EquipDef("{1}"))
            .Build();

    private static CardDefinition Banner() => CardDefinition.Artifact("Fixture Banner", "{2}")
        .WithAbility(Gets(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), 1, 1))
        .Build();

    private Permanent OnBattlefield(CardDefinition definition, Player? owner = null)
    {
        var card = (Permanent)DefinitionBuild.Build(definition, owner ?? Alice);
        _game.Place(owner ?? Alice, card);
        return card;
    }

    private Creature Bear(Player? owner = null, int power = 2, int toughness = 2)
    {
        var bear = new Creature("Fixture Bear", "{1}{G}", power, toughness);
        bear.SetOwner(owner ?? Alice);
        bear.SetController(owner ?? Alice);
        return _game.Place(owner ?? Alice, bear);
    }

    private async Task Equip(Permanent equipment, Creature host)
    {
        var player = equipment.Controller!;
        _game.SetTurn(player);
        var equip = equipment.Abilities.OfType<EquipActivatedAbility>().Should().ContainSingle().Subject;
        _game.AddMana(player, "{1}");
        (await _game.ActivateAsync(player, equip, host)).Should().BeTrue("{0} is equipped (CR 702.6a)", equipment.Name);
        await _game.ResolveAsync();
        equipment.AttachedTo.Should().BeSameAs(host);
    }

    private static void Stats(Permanent creature, int power, int toughness, string because) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness()).Should().Be((power, toughness), because);

    [Fact]
    public async Task ADefinitionEquipment_ChangesOnlyTheCreatureItIsOn_AsLongAsItIsOnIt()
    {
        var first = Bear();
        var second = Bear();
        var theirs = Bear(Bob);
        var blade = OnBattlefield(Blade());
        blade.HasEffectiveKeyword("Equip").Should().BeTrue("equip is a keyword ability (CR 702.6a)");
        Stats(first, 2, 2, "nothing is equipped yet (CR 301.5)");

        await Equip(blade, first);
        Stats(first, 4, 3, "the static ability changes the equipped creature (CR 611.3a, 613.4c)");
        Stats(second, 2, 2, "and no other");
        Stats(theirs, 2, 2, "and no other");

        await Equip(blade, second);
        Stats(first, 2, 2, "the change follows the host (CR 301.5c)");
        Stats(second, 4, 3, "and the new host has it");

        _game.Leave(blade, ZoneType.Hand);
        Stats(second, 2, 2, "the ability functions only on the battlefield (CR 113.6, 611.3b)");

        _game.Place(Alice, blade);
        Stats(second, 2, 2, "it returns as a new object, on nothing (CR 400.7)");
        await Equip(blade, first);
        Stats(first, 4, 3, "and works again, once");
    }

    [Fact]
    public async Task AStaticThatLowersToughness_KillsTheCreatureItTakesToZero()
    {
        var small = Bear(power: 1, toughness: 1);
        var big = Bear(power: 3, toughness: 3);
        var gear = OnBattlefield(Blade(4, -1, "Fixture Gear"));

        await Equip(gear, big);
        Stats(big, 7, 2, "+4/-1 (CR 613.4c)");

        var equip = gear.Abilities.OfType<EquipActivatedAbility>().Single();
        _game.AddMana(Alice, "{1}");
        (await _game.ActivateAsync(Alice, equip, small)).Should().BeTrue();
        await _game.ResolveAsync();
        _game.CheckStateBasedActions();
        small.Zone.Should().Be(ZoneType.Graveyard, "a creature with toughness 0 is put into its owner's graveyard (CR 704.5f)");
        gear.Zone.Should().Be(ZoneType.Battlefield);
        gear.AttachedTo.Should().BeNull("CR 704.5n");
    }

    [Fact]
    public async Task ASourceThatLosesAllAbilities_StopsChangingTheCreature()
    {
        var bear = Bear();
        var blade = OnBattlefield(Blade());
        await Equip(blade, bear);

        var silencer = Bear(Bob);
        var silence = AbilityEffects.PermanentsLoseAll(silencer, ObjectFilter.Is(CardType.Artifact));
        _game.Services.Effects.Register(silence);
        Stats(bear, 2, 2, "the Equipment no longer has the ability (CR 613.1f, 613.6)");

        _game.Services.Effects.Unregister(silence);
        Stats(bear, 4, 3, "it has the ability again");
    }

    [Fact]
    public void AStaticOfPermanents_FollowsItsController()
    {
        var mine = Bear();
        var theirs = Bear(Bob);
        var banner = OnBattlefield(Banner());
        Stats(mine, 3, 3, "creatures you control (CR 109.5)");
        Stats(theirs, 2, 2, "not an opponent's");

        _game.Services.Effects.Register(ControlEffects.Gain(banner, Bob));
        banner.Controller.Should().Be(Bob);
        Stats(mine, 2, 2, "\"you\" is the banner's controller now (CR 109.5, 613.1b)");
        Stats(theirs, 3, 3, "\"you\" is the banner's controller now");
    }

    [Fact]
    public async Task ATokenCopy_HasItsOwnStaticAbilityAndEquipAbility()
    {
        var first = Bear();
        var second = Bear();
        var blade = OnBattlefield(Blade());
        await Equip(blade, first);

        var copy = (Permanent)TokenFactory.CreateCopies(blade, Alice, 1, _game.Services.Zones).Single();
        copy.AttachedTo.Should().BeNull("attachment is not copiable (CR 707.2)");
        copy.HasEffectiveKeyword("Equip").Should().BeTrue();
        Stats(first, 4, 3, "the original still works alone");
        await Equip(copy, second);
        Stats(second, 4, 3, "the copy has the printed static ability (CR 707.2)");

        _game.Leave(blade, ZoneType.Exile);
        Stats(first, 2, 2, "the original is gone");
        Stats(second, 4, 3, "the copy's effect is its own");
    }

    [Fact]
    public async Task APermanentThatBecomesACopy_GetsTheStaticAbilityThroughTheCopyHost()
    {
        var first = Bear();
        var second = Bear();
        var blade = OnBattlefield(Blade());
        var rock = new Artifact("Fixture Rock", "{1}");
        rock.SetOwner(Alice);
        rock.SetController(Alice);
        _game.Place(Alice, rock);
        await Equip(blade, first);

        CopyEffects.RegisterCopy(_game.Services.Effects, rock, blade);
        _game.Services.Effects.SyncAbilityGrants();
        rock.HasEffectiveKeyword("Equip").Should().BeTrue("the keyword is copiable (CR 707.2)");
        await Equip(rock, second);
        Stats(second, 4, 3, "the copy has the static ability (CR 707.2)");
        Stats(first, 4, 3, "and the original is unchanged");

        _game.Leave(rock, ZoneType.Graveyard);
        Stats(second, 2, 2, "the copy left (CR 400.7)");
        _game.Place(Alice, rock);
        Stats(second, 2, 2, "the card that returns is a rock again");
    }

    [Fact]
    public async Task ASimulationCopy_HasItsOwnEffect()
    {
        var bear = Bear();
        var blade = OnBattlefield(Blade());
        await Equip(blade, bear);

        var fork = GameStateCloner.Clone(_game.Game.Players);
        var forkGame = fork.Players[0].Game!;
        var forkBlade = (Permanent)fork.CardMap[blade.InstanceId];
        var forkBear = (Permanent)fork.CardMap[bear.InstanceId];
        using (forkGame.EnterScope())
        {
            forkBlade.AttachedTo.Should().BeSameAs(forkBear);
            Stats(forkBear, 4, 3, "the copy of the game has the effect");

            forkGame.Services.Zones.MoveCard(forkBlade, ZoneType.Battlefield, ZoneType.Exile);
            Stats(forkBear, 2, 2, "and it ends with the copy of the Equipment");
        }
        Stats(bear, 4, 3, "the live game keeps its own");
    }

    /// <summary>Every read of a static ability's marker asks for the permanent's copy effect. In a game with none,
    /// that allocates nothing, so a definition's static costs what the same effect from a factory costs.</summary>
    [Fact]
    public void AskingForACopyEffect_AllocatesNothingInAGameWithNone()
    {
        var blade = OnBattlefield(Blade());
        var effects = _game.Services.Effects;
        CopyGifts.Latest(effects, blade).Should().BeNull();

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) CopyGifts.Latest(effects, blade);

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
    }

    [Fact]
    public void ASelectorReadingPower_IsRefusedBeforeItCanReenterTheLayerPass()
    {
        // A +1/+1 banner takes a 2/2 across the threshold, so this effect must wait for it (CR 613.8).
        var definition = CardDefinition.Artifact("Fixture Threshold", "{2}")
            .WithAbility(Gets(Selector.Permanents(ObjectFilter.PowerAtLeast(3)), 0, 1)).Build();
        var build = () => DefinitionBuild.Build(definition, Alice);
        build.Should().Throw<NotSupportedException>().WithMessage("*7c dependency*");
    }

    [Fact]
    public void AFormulaCountingByPower_IsAlsoALayerSevenDependency()
    {
        var count = Quantity.Count(Selector.Permanents(ObjectFilter.PowerAtLeast(3)));
        var definition = CardDefinition.Artifact("Fixture Threshold", "{2}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,
                new LayerPart.PtModify(PtFormula.Each(count))))).Build();
        var build = () => DefinitionBuild.Build(definition, Alice);
        build.Should().Throw<NotSupportedException>().WithMessage("*7c dependency*");
    }

    [Fact]
    public void AQuantityThatTheLiveServiceCannotEvaluate_IsRefusedAtBuildTime()
    {
        var count = Quantity.CardTypesAmong(Selector.CardsIn(ZoneType.Graveyard));
        var definition = CardDefinition.Artifact("Fixture Graveyard", "{2}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,
                new LayerPart.PtModify(PtFormula.Each(count))))).Build();
        var build = () => DefinitionBuild.Build(definition, Alice);
        build.Should().Throw<NotSupportedException>().WithMessage("*fixed power and toughness*");
    }

    [Fact]
    public void AStaticWithAnExplicitDuration_IsRefused()
    {
        var effect = new ContinuousEffectDef(Selector.AttachedTo,
            [new LayerPart.PtModify(PtFormula.Of(1, 1))], DurationDef.UntilEndOfTurn);
        var definition = CardDefinition.Artifact("Fixture Duration", "{2}")
            .WithAbility(new AbilityDef.Static(effect)).Build();
        var build = () => DefinitionBuild.Build(definition, Alice);
        build.Should().Throw<NotSupportedException>().WithMessage("*battlefield duration*");
    }

    [Fact]
    public void AStaticChangingCardsInAnotherZone_IsRefused()
    {
        var definition = CardDefinition.Artifact("Fixture Graveyard", "{2}")
            .WithAbility(Gets(Selector.CardsIn(ZoneType.Graveyard), 1, 1)).Build();
        var build = () => DefinitionBuild.Build(definition, Alice);
        build.Should().Throw<NotSupportedException>().WithMessage("*selector*");
    }

    [Fact]
    public async Task ACopyReplacesThePrintedBonusUntilItEnds()
    {
        var bear = Bear();
        var blade = OnBattlefield(Blade());
        var gear = OnBattlefield(Blade(4, -1, "Fixture Gear"));
        var effects = _game.Services.Effects;
        var printed = effects.RegisteredEffects.OfType<DefinedStaticEffect>().Single(e => e.Anchor == blade);
        var before = printed.Timestamp;
        await Equip(blade, bear);
        printed.Timestamp.Should().Be(blade.Timestamp);
        printed.Timestamp.CompareTo(before).Should().BePositive("attaching renews the timestamp (CR 613.7e)");

        var copy = CopyEffects.RegisterCopy(effects, blade, gear);
        effects.SyncAbilityGrants();
        Stats(bear, 6, 1, "the copy has only the copied ability (CR 707.2)");
        var silence = AbilityEffects.PermanentsLoseAll(Bear(Bob), ObjectFilter.Is(CardType.Artifact));
        effects.Register(silence);
        Stats(bear, 2, 2, "layer 6 removes the copied ability before layer 7c");
        effects.Unregister(silence);
        Stats(bear, 6, 1, "the copy is still in effect");
        effects.Unregister(copy);
        effects.SyncAbilityGrants();
        Stats(bear, 4, 3, "the original ability applies again");
    }

    [Fact]
    public void AStaticOfTwoLayers_IsRefused()
    {
        var definition = CardDefinition.Artifact("Fixture Wing", "{2}")
            .WithSubtypes(CardSubtype.Equipment)
            .WithAbility(Gets(Selector.AttachedTo, 1, 1, new LayerPart.Abilities(AbilityChange.AddKeywords("Flying"))))
            .Build();

        var build = () => DefinitionBuild.Build(definition, Alice);

        build.Should().Throw<NotSupportedException>().WithMessage("*more than one layer*#5940*");
    }

    [Fact]
    public void AStaticOfALayerWithNoFrame_IsRefused()
    {
        var definition = CardDefinition.Artifact("Fixture Banner of Wings", "{2}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
                new LayerPart.Abilities(AbilityChange.AddKeywords("Flying")))))
            .Build();

        var build = () => DefinitionBuild.Build(definition, Alice);

        build.Should().Throw<NotSupportedException>().WithMessage("*only a power and toughness change*");
    }

    [Fact]
    public void ACharacteristicDefiningAbility_IsRefused()
    {
        var definition = CardDefinition.Creature("Fixture Lhurgoyf", "{2}{G}", 0, 1)
            .WithAbility(new AbilityDef.Static(
                ContinuousEffectDef.Of(Selector.Source, new LayerPart.PtCda(PtFormula.Of(1, 2))),
                characteristicDefining: true))
            .Build();

        var build = () => DefinitionBuild.Build(definition, Alice);

        build.Should().Throw<NotSupportedException>().WithMessage("*every zone*");
    }
}
