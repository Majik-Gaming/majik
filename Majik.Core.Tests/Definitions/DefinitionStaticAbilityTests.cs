using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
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

    private Permanent PlaceManaValueBanner() => OnBattlefield(CardDefinition.Artifact("Fixture Banner", "{2}")
        .WithAbility(Gets(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl
            & ObjectFilter.DuringYourTurn & ObjectFilter.PermanentManaValueAtLeast(4)), 1, 1))
        .Build());

    [Fact]
    public void ManaValueStaticReadsTheCurrentTurnControllerAndCopyCost()
    {
        using var scope = _game.Game.EnterScope();
        var banner = PlaceManaValueBanner();
        var cheap = OnBattlefield(CardDefinition.Creature("Fixture Cheap", "{X}{X}{3}", 2, 2).Build());
        var dear = OnBattlefield(CardDefinition.Creature("Fixture Dear", "{X}{4}", 2, 2).Build(), Bob);
        _game.SetTurn(Alice);
        Stats(cheap, 2, 2, "X counts as zero on the battlefield (CR 202.3e)");
        Stats(dear, 2, 2, "an opponent controls it");

        CopyEffects.RegisterCopy(_game.Services.Effects, cheap, dear, expiresAtEndOfTurn: true);
        Stats(cheap, 3, 3, "the copy uses the copied cost (CR 707.2)");
        _game.Services.Effects.ExpireEndOfTurn();
        Stats(cheap, 2, 2, "the copy effect ended");

        _game.Services.Effects.Register(ControlEffects.Gain(banner, Bob));
        Stats(dear, 2, 2, "it is still Alice's turn (CR 109.5)");
        _game.SetTurn(Bob, turn: 2);
        Stats(dear, 3, 3, "it is now the banner's controller's turn");
        _game.SetTurn(Alice, turn: 3);
        Stats(dear, 2, 2, "the grant ends when the active player changes");
    }

    [Fact]
    public void ManaValueStaticDistinguishesATransformedCardFromACopyOfItsBackFace()
    {
        using var scope = _game.Game.EnterScope();
        var filter = ObjectFilter.DuringYourTurn & ObjectFilter.YouControl & ObjectFilter.PermanentManaValueAtLeast(4);
        OnBattlefield(CardDefinition.Artifact("Fixture Banner", "{2}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(filter), Keywords("Haste"))))
            .Build());
        _game.SetTurn(Alice);
        var front = CardDefinition.Creature("Fixture Front", "{3}{G}", 2, 2).Build().Faces[0];
        var back = CardDefinition.Creature("Fixture Back", "", 2, 2).Build().Faces[0];
        var print = new CardDefinition("Fixture Front // Fixture Back", Layout.Transform, Seq.Of(front, back));
        var original = OnBattlefield(print);
        var copier = OnBattlefield(print);
        original.MdfcState!.Transform();
        copier.MdfcState!.Transform();
        original.HasEffectiveKeyword("Haste").Should().BeTrue("its own back face uses the front's mana value (CR 202.3b)");
        copier.HasEffectiveKeyword("Haste").Should().BeTrue("both face-up cards qualify before the copy effect");

        CopyEffects.RegisterCopy(_game.Services.Effects, copier, original);
        copier.HasEffectiveKeyword("Haste").Should().BeFalse("a card copying a back face has mana value zero (CR 202.3b)");
        var layered = LegacyBoard.Capture(_game.Game).Compute();
        layered[original.Ref].HasKeyword("Haste").Should().BeTrue();
        layered[copier.Ref].HasKeyword("Haste").Should().BeFalse();

        original.MarkFaceDown();
        original.HasEffectiveKeyword("Haste").Should().BeFalse("a face-down permanent has no mana cost (CR 708.2a)");
    }

    [Fact]
    public void ACompoundPermanentManaValueFilterCanBeWrittenInADefinition()
    {
        var filter = ObjectFilter.DuringYourTurn & ObjectFilter.YouControl & ObjectFilter.PermanentManaValueAtLeast(4)
            & ((ObjectFilter.Is(CardType.Artifact) & !ObjectFilter.Is(CardSubtype.Equipment))
                | (ObjectFilter.Is(CardType.Enchantment) & !ObjectFilter.Is(CardSubtype.Aura)));

        new Majik.Core.CardText.DefinitionSourceWriter("Fixture Banner").Filter(filter).Should().Be(
            "(((ObjectFilter.DuringYourTurn & ObjectFilter.YouControl) & ObjectFilter.PermanentManaValueAtLeast(4)) & "
            + "((ObjectFilter.Is(CardType.Artifact) & !ObjectFilter.Is(CardSubtype.Equipment)) | "
            + "(ObjectFilter.Is(CardType.Enchantment) & !ObjectFilter.Is(CardSubtype.Aura))))");
    }

    private static AbilityDef.Static Animates(ObjectFilter filter) => new(ContinuousEffectDef.Of(Selector.Permanents(filter),
        new LayerPart.Type(TypeChange.Add(types: [CardType.Creature], subtypes: [CardSubtype.Elemental])),
        Keywords("Haste", "Indestructible"),
        new LayerPart.PtSet(PtFormula.Of(4, 4))));

    private static ObjectFilter EligibleArtifacts => ObjectFilter.DuringYourTurn & ObjectFilter.YouControl
        & ObjectFilter.PermanentManaValueAtLeast(4) & ObjectFilter.Is(CardType.Artifact) & !ObjectFilter.Is(CardSubtype.Equipment);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StaticAnimationUsesTypeDependenciesRegardlessOfTimestamp(bool sourceEnteredFirst)
    {
        using var scope = _game.Game.EnterScope();
        _game.SetTurn(Alice);
        var target = OnBattlefield(CardDefinition.Creature("Fixture Candidate", "{4}", 2, 2).Build());
        var plain = OnBattlefield(CardDefinition.Artifact("Fixture Artifact", "{4}").Build());
        var equipment = OnBattlefield(CardDefinition.Artifact("Fixture Equipment", "{4}")
            .WithSubtype(CardSubtype.Equipment).Build());
        var animation = CardDefinition.Artifact("Fixture Animation", "{3}").WithAbility(Animates(EligibleArtifacts)).Build();
        if (sourceEnteredFirst) OnBattlefield(animation);
        var addition = TypeEffects.AddType(target, CardType.Artifact);
        _game.Services.Effects.Register(addition);
        if (!sourceEnteredFirst) OnBattlefield(animation);

        target.GetEffectiveSubtypes().Should().Contain(CardSubtype.Elemental, "layer 4 applies the dependency before selecting (CR 613.8)");
        target.HasEffectiveKeyword("Indestructible").Should().BeTrue();
        _game.Services.Effects.EffectiveKeywords(target).Should().Contain("Haste");
        Stats(target, 4, 4, "7b uses the same set that began in layer 4 (CR 613.6)");
        plain.IsEffectivelyCreature().Should().BeTrue();
        plain.Counters.Add(CounterType.PlusOnePlusOne, 1);
        Stats(plain, 5, 5, "the 7c counter follows the base set (CR 613.4)");
        equipment.IsEffectivelyCreature().Should().BeFalse();

        _game.Services.Effects.Unregister(addition);
        target.GetEffectiveSubtypes().Should().NotContain(CardSubtype.Elemental);
        target.HasEffectiveKeyword("Haste").Should().BeFalse();
        Stats(target, 2, 2, "the set is recomputed when the effect that made it an artifact ends");
        _game.SetTurn(Bob, turn: 2);
        plain.IsEffectivelyCreature().Should().BeFalse();
    }

    [Fact]
    public void AStaticAnimationRejectsAnUnsupportedOptionalDrawBeforeAnyRecipientEnters()
    {
        using var scope = _game.Game.EnterScope();
        var definition = AnimatesWithDraw(2, optional: true);
        var build = () => DefinitionBuild.Build(definition, Alice);
        build.Should().Throw<NotSupportedException>().WithMessage("*combat-damage draw trigger*");
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public void AStaticAnimationBuildsSupportedDrawsWhenARecipientEnters(int count, bool optional)
    {
        using var scope = _game.Game.EnterScope();
        OnBattlefield(AnimatesWithDraw(count, optional));
        var recipient = OnBattlefield(CardDefinition.Artifact("Fixture Recipient", "{4}").Build());
        recipient.Abilities.OfType<TriggeredAbility>().Should().ContainSingle();
    }

    private static CardDefinition AnimatesWithDraw(int count, bool optional) => CardDefinition.Enchantment("Fixture Animator", "{4}")
        .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
            new LayerPart.Abilities(AbilityChange.Add(new TriggeredAbilityDef(new TriggerDef.CombatDamageSelf(TriggerPlayer.APlayer),
                new EffectDef.Draw(new QuantityDef.Fixed(count))) { Optional = optional })),
            new LayerPart.PtSet(PtFormula.Of(4, 4)))))
        .Build();

    [Fact]
    public void StaticAnimationKeepsItsStartedSetAfterTheSourceAndRecipientLoseAbilities()
    {
        using var scope = _game.Game.EnterScope();
        _game.SetTurn(Alice);
        var source = OnBattlefield(CardDefinition.Artifact("Fixture Animation", "{3}")
            .WithAbility(Animates(EligibleArtifacts & !ObjectFilter.Is(CardType.Creature))).Build());
        var target = OnBattlefield(CardDefinition.Artifact("Fixture Candidate", "{4}").Build());
        var silencer = Bear(Bob);
        var silence = AbilityEffects.PermanentsLoseAll(silencer, ObjectFilter.Is(CardType.Artifact));
        _game.Services.Effects.Register(silence);

        source.Abilities.Should().BeEmpty();
        target.IsEffectivelyCreature().Should().BeTrue();
        Stats(target, 4, 4, "later parts apply after the source loses its abilities (CR 613.6)");
        target.HasEffectiveKeyword("Haste").Should().BeFalse("the recipient's later ability loss removes the grant (CR 613.7)");

        _game.Services.Effects.Unregister(silence);
        target.HasEffectiveKeyword("Haste").Should().BeTrue("the target was in the set before it became a creature");
    }

    [Fact]
    public void StaticAnimationReplaysConflictingTypeWritesInDependencyOrder()
    {
        using var scope = _game.Game.EnterScope();
        _game.SetTurn(Alice);
        var target = OnBattlefield(CardDefinition.Creature("Fixture Candidate", "{4}", 2, 2)
            .WithType(CardType.Artifact).WithSubtype(CardSubtype.Elemental).Build());
        OnBattlefield(CardDefinition.Artifact("Fixture Animation", "{3}")
            .WithAbility(Animates(EligibleArtifacts & !ObjectFilter.Is(CardSubtype.Elemental))).Build());
        Stats(target, 2, 2, "the printed Elemental does not qualify");

        _game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(target));
        target.GetEffectiveSubtypes().Should().Contain(CardSubtype.Elemental,
            "the removal changes membership so it precedes the older animation (CR 613.8)");
        target.HasEffectiveKeyword("Haste").Should().BeTrue();
        target.GetEffectiveSubtypes().Should().Contain(CardSubtype.Elemental, "the full characteristic read preserves the same order");
        Stats(target, 4, 4, "the later layers use the recipients selected after the dependency");
    }

    [Fact]
    public void StaticAnimationFollowsItsShownFaceAndTheWinningCopy()
    {
        using var scope = _game.Game.EnterScope();
        _game.SetTurn(Alice);
        var front = CardDefinition.Creature("Fixture Animating Face", "{3}", 2, 2)
            .WithAbility(Animates(EligibleArtifacts)).Build().Faces[0];
        var back = CardDefinition.Creature("Fixture Other Face", "", 2, 2).Build().Faces[0];
        var original = OnBattlefield(new CardDefinition("Fixture Animating Face // Fixture Other Face", Layout.Transform,
            Seq.Of(front, back)));
        var copier = OnBattlefield(CardDefinition.Creature("Fixture Copy", "{3}", 2, 2).Build(), Bob);
        var aliceArtifact = OnBattlefield(CardDefinition.Artifact("Fixture First Artifact", "{4}").Build());
        var bobArtifact = OnBattlefield(CardDefinition.Artifact("Fixture Second Artifact", "{4}").Build(), Bob);

        Stats(aliceArtifact, 4, 4, "the animation is on the face that is up");
        CopyEffects.RegisterCopy(_game.Services.Effects, copier, original);
        original.MdfcState!.Transform();
        aliceArtifact.IsEffectivelyCreature().Should().BeFalse("turning the source to another face ends its animation");

        _game.SetTurn(Bob, turn: 2);
        Stats(bobArtifact, 4, 4, "the copy owns the animation from the face it copied (CR 707.2)");
        copier.MarkFaceDown();
        bobArtifact.IsEffectivelyCreature().Should().BeFalse("face-down status hides the static ability in layer 1 (CR 708.2)");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CopiedStaticAnimationSurvivesAbilityLossInEitherTimestampOrder(bool lossFirst)
    {
        using var scope = _game.Game.EnterScope();
        _game.SetTurn(Bob);
        var original = OnBattlefield(CardDefinition.Artifact("Fixture Animation", "{3}")
            .WithAbility(Animates(EligibleArtifacts)).Build());
        var copier = OnBattlefield(CardDefinition.Artifact("Fixture Copy", "{3}").Build(), Bob);
        var target = OnBattlefield(CardDefinition.Artifact("Fixture Candidate", "{4}").Build(), Bob);
        var loss = AbilityEffects.LoseAll(copier);
        if (lossFirst) _game.Services.Effects.Register(loss);
        CopyEffects.RegisterCopy(_game.Services.Effects, copier, original);
        if (!lossFirst) _game.Services.Effects.Register(loss);

        copier.Abilities.Should().BeEmpty();
        target.IsEffectivelyCreature().Should().BeTrue();
        Stats(target, 4, 4, "the copied static started before layer 6 (CR 613.6)");
        target.HasEffectiveKeyword("Haste").Should().BeTrue();
        var snapshot = LegacyBoard.Capture(_game.Game).Compute()[target.Ref];
        snapshot.Is(CardType.Creature).Should().BeTrue();
        snapshot.Power.Should().Be(4);
        snapshot.HasKeyword("Haste").Should().BeTrue();
    }

    [Fact]
    public void AbilityLossAndACopiedSelfAnimatingStaticReconcile()
    {
        using var scope = _game.Game.EnterScope();
        _game.SetTurn(Bob);
        var original = OnBattlefield(CardDefinition.Artifact("Fixture Animation", "{4}")
            .WithAbility(Animates(EligibleArtifacts)).Build());
        var copier = OnBattlefield(CardDefinition.Artifact("Fixture Copy", "{4}").Build(), Bob);
        var effects = _game.Services.Effects;
        CopyEffects.RegisterCopy(effects, copier, original);
        var silencer = OnBattlefield(CardDefinition.Enchantment("Fixture Silencer", "{2}").Build());
        // Bound the reconciliation so a regression fails the case instead of hanging the testhost.
        var remainingPasses = 12;
        effects.Register(AbilityEffects.PermanentsHave(silencer, ObjectFilter.Any, GrantedAbility.Keyword("Flying"),
            onlyWhile: _ => --remainingPasses > 0 ? false : throw new InvalidOperationException("Ability grants did not settle.")));
        effects.Register(AbilityEffects.PermanentsLoseAll(silencer, ObjectFilter.Is(CardType.Creature)));

        copier.IsEffectivelyCreature().Should().BeTrue();
        Stats(copier, 4, 4, "layer 7 still applies after layer 6 removes the copied ability");
        copier.Abilities.Should().BeEmpty();
        copier.HasEffectiveKeyword("Haste").Should().BeFalse("the later layer-6 effect removes the earlier keyword grant (CR 613.7)");
        var snapshot = LegacyBoard.Capture(_game.Game).Compute()[copier.Ref];
        snapshot.Is(CardType.Creature).Should().BeTrue();
        snapshot.Power.Should().Be(4);
        snapshot.HasKeyword("Haste").Should().BeFalse();
    }

    [Fact]
    public void ACopiedRingBearerKeepsItsExternalTypeEffectWithAnAnimatorRegistered()
    {
        using var scope = _game.Game.EnterScope();
        _game.SetTurn(Bob);
        var original = Bear(Bob);
        var bearer = Bear();
        var effects = _game.Services.Effects;
        CopyEffects.RegisterCopy(effects, bearer, original);
        Alice.TheRingTemptsYou(bearer);
        bearer.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();

        OnBattlefield(CardDefinition.Artifact("Fixture Animation", "{3}")
            .WithAbility(Animates(EligibleArtifacts)).Build());
        var copyOfBearer = Bear(Bob);
        CopyEffects.RegisterCopy(effects, copyOfBearer, bearer);

        bearer.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeTrue();
        copyOfBearer.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
        var snapshot = LegacyBoard.Capture(_game.Game).Compute();
        snapshot[bearer.Ref].Supertypes.Should().Contain(CardSupertype.Legendary);
        snapshot[copyOfBearer.Ref].Supertypes.Should().NotContain(CardSupertype.Legendary);

        Alice.TheRingTemptsYou(Bear());
        bearer.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
    }

    [Fact]
    public void ObservingCharacteristicsKeepsTypeLayerResultsSeparateFromLiveReads()
    {
        using var scope = _game.Game.EnterScope();
        var permanent = OnBattlefield(CardDefinition.Artifact("Fixture Candidate", "{2}").Build());
        OnBattlefield(CardDefinition.Artifact("Fixture Animation", "{3}")
            .WithAbility(Animates(EligibleArtifacts)).Build());
        var effects = _game.Services.Effects;
        var animate = true;
        effects.Register(new KaitoAnimateEffect(permanent, () => animate));

        permanent.IsEffectivelyCreature().Should().BeTrue();
        animate = false;
        effects.Observe(permanent.IsEffectivelyCreature).Should().BeFalse("an observation reads its own cache");
        permanent.IsEffectivelyCreature().Should().BeTrue("the live cache is restored after the observation");

        effects.Clear();
        var readAndThrow = () => effects.Observe<bool>(() =>
        {
            permanent.IsEffectivelyCreature().Should().BeFalse();
            throw new InvalidOperationException("Observation interrupted.");
        });
        readAndThrow.Should().Throw<InvalidOperationException>().WithMessage("Observation interrupted.");
        animate = true;
        permanent.IsEffectivelyCreature().Should().BeTrue("the interrupted cold observation cannot seed the live cache");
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

        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 1000; i++) CopyGifts.Latest(effects, blade);
        }).AtMost(0);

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
        var count = Quantity.GreatestManaValue(Selector.CardsIn(ZoneType.Hand));
        var definition = CardDefinition.Artifact("Fixture Hand", "{2}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,
                new LayerPart.PtModify(PtFormula.Each(count))))).Build();
        var build = () => DefinitionBuild.Build(definition, Alice);
        build.Should().Throw<NotSupportedException>().WithMessage("*this quantity has no static power and toughness frame*");
    }

    [Fact]
    public void AStaticWithAnExplicitDuration_IsRefused()
    {
        var effect = new ContinuousEffectDef(Selector.AttachedTo,
            [new LayerPart.PtModify(PtFormula.Of(1, 1))], DurationDef.UntilEndOfTurn);
        var definition = CardDefinition.Artifact("Fixture Duration", "{2}")
            .WithAbility(new AbilityDef.Static(effect)).Build();
        var build = () => DefinitionBuild.Build(definition, Alice);
        build.Should().Throw<NotSupportedException>().WithMessage("*duration while its ability exists*");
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

    private static CardDefinition Wing(params LayerPart[] parts) => CardDefinition.Artifact("Fixture Wing", "{2}")
        .WithSubtypes(CardSubtype.Equipment)
        .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo, parts)))
        .WithAbility(new EquipDef("{1}"))
        .Build();

    private static LayerPart Keywords(params string[] keywords) => new LayerPart.Abilities(AbilityChange.AddKeywords(keywords));

    /// <summary>#5940 — a static of power and toughness and of keywords is one effect with a part in each layer: 7c and 6
    /// (CR 613.1f, 613.4c, 613.6), and the equipped creature has both while it is equipped and no longer after.</summary>
    [Fact]
    public async Task AStaticOfPowerAndKeywords_GivesBothToTheEquippedCreature_AndOnlyWhileItIsEquipped()
    {
        var first = Bear();
        var second = Bear();
        var wing = OnBattlefield(Wing(new LayerPart.PtModify(PtFormula.Of(1, 1)), Keywords("Flying", "Lifelink")));
        first.HasEffectiveKeyword("Flying").Should().BeFalse("nothing is equipped yet (CR 301.5)");

        await Equip(wing, first);
        Stats(first, 3, 3, "the change of 7c");
        first.HasEffectiveKeyword("Flying").Should().BeTrue("the keywords of layer 6");
        first.HasEffectiveKeyword("Lifelink").Should().BeTrue();
        second.HasEffectiveKeyword("Flying").Should().BeFalse("only the equipped creature (CR 301.5c)");

        await Equip(wing, second);
        first.HasEffectiveKeyword("Flying").Should().BeFalse("the keywords follow the host");
        Stats(first, 2, 2, "and so does the change");
        second.HasEffectiveKeyword("Flying").Should().BeTrue();

        _game.Leave(wing, ZoneType.Hand);
        second.HasEffectiveKeyword("Flying").Should().BeFalse("the static ability ends with the Equipment (CR 611.3b)");
        Stats(second, 2, 2, "and its change with it");
    }

    /// <summary>CR 613.6, 613.7e — a host that loses all its abilities keeps the change and loses the keywords; the same
    /// ability on the host again gives it back.</summary>
    [Fact]
    public async Task AStaticOfPowerAndKeywords_TheHostLosingAllAbilities_KeepsTheChangeAndLosesTheKeywords()
    {
        var host = Bear();
        var wing = OnBattlefield(Wing(new LayerPart.PtModify(PtFormula.Of(2, 0)), Keywords("Trample")));
        await Equip(wing, host);
        host.HasEffectiveKeyword("Trample").Should().BeTrue();

        var silence = AbilityEffects.PermanentsLoseAll(Bear(Bob), ObjectFilter.Is(CardType.Creature));
        _game.Services.Effects.Register(silence);

        Stats(host, 4, 2, "layer 7c is not an ability: the change stays");
        host.HasEffectiveKeyword("Trample").Should().BeFalse("a creature that loses all abilities has none the Equipment gave it (CR 613.1f)");
    }

    /// <summary>CR 613.1f — a keyword for a group of permanents is the same effect on a larger selector.</summary>
    [Fact]
    public void AStaticOfKeywords_ForAGroup_GivesThemToTheGroupOnly()
    {
        var ours = Bear();
        var theirs = Bear(Bob);
        OnBattlefield(CardDefinition.Artifact("Fixture Banner of Wings", "{2}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), Keywords("Flying"))))
            .Build());

        ours.HasEffectiveKeyword("Flying").Should().BeTrue();
        theirs.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Fact]
    public async Task AFlippedEntrantKeepsItsTopHalfManaValueForEntryRules()
    {
        StripAbilitiesFromExpensiveEnchantments();
        var homura = (Permanent)_game.Place(Alice, "Homura, Human Ascendant // Homura's Essence");
        _game.Services.Replacements.Register(new EntersTappedReplacement(homura));

        _game.Leave(homura, ZoneType.Graveyard);
        await _game.ResolveAsync();

        homura.Zone.Should().Be(ZoneType.Battlefield);
        homura.GetEffectiveManaValue().Should().Be(6);
        homura.IsTapped.Should().BeFalse("the flipped enchantment loses its entry replacement at mana value six");
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 5)]
    public async Task ARoomEntryUsesTheManaValueOfTheDoorThatWillBeUnlocked(int? door, int manaValue)
    {
        StripAbilitiesFromExpensiveEnchantments();
        var room = (Permanent)_game.Place(Alice, "Bottomless Pool // Locker Room", door.HasValue ? ZoneType.Hand : ZoneType.Exile);
        _game.Services.Replacements.Register(new EntersTappedReplacement(room));

        if (door is { } ordinal)
        {
            if (ordinal == 0) _game.Script(Alice).QueueTargets([Bear(Bob)]);
            _game.AddMana(Alice, "{U}{U}{U}{U}{U}");
            (await _game.ActAsync(Alice, new PriorityAction.CastSpell(room, [],
                AlternativeCost: new RoomDoorCastCost(room.PrintedDefinition!, ordinal)))).Should().BeTrue();
            await _game.ResolveAsync();
        }
        else
        {
            await _game.EnterAsync(Alice, room);
        }

        room.Zone.Should().Be(ZoneType.Battlefield);
        room.GetEffectiveManaValue().Should().Be(manaValue);
        room.IsTapped.Should().Be(manaValue < 4, "only the expensive door makes the Room lose its entry replacement");
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 5, 4)]
    public async Task ARoomSpellCopyUsesTheSameEntryDoorAsTheOriginal(int door, int manaValue, int minimum)
    {
        using var scope = _game.Game.EnterScope();
        const string roomName = "Bottomless Pool // Locker Room";
        var source = OnBattlefield(CardDefinition.Artifact("Fixture Banner", "{2}").Build());
        var qualifying = ObjectFilter.Is(CardType.Enchantment) & ObjectFilter.PermanentManaValueAtLeast(minimum);
        _game.Services.Effects.Register(TypeEffects.GrantSupertype(source, Selector.Permanents(qualifying), CardSupertype.Snow));
        _game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            static (move, _) => move.ToZone == ZoneType.Battlefield && move.EntersWithSupertype(CardSupertype.Snow),
            static (move, _) => move with { EntersTapped = true }));

        var room = (Permanent)_game.Place(Alice, roomName, ZoneType.Hand);
        if (door == 0)
        {
            _game.Script(Alice).QueueTargets([Bear(Bob)]);
            _game.Script(Bob).QueueTargets([Bear(Alice)]);
        }
        _game.AddMana(Alice, "{U}{U}{U}{U}{U}");
        (await _game.ActAsync(Alice, new PriorityAction.CastSpell(room, [],
            AlternativeCost: new RoomDoorCastCost(room.PrintedDefinition!, door)))).Should().BeTrue();
        SpellCopier.PushCopyOfTopSpell(_game.Services.Stack, (Majik.Core.Spells.Spell)_game.Services.Stack.Top!, Bob);
        await _game.ResolveAsync();

        var spellCopy = Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Should().ContainSingle(p => p.IsToken).Which;
        var battlefieldCopy = TokenFactory.CreateCopies(room, Bob, zones: _game.Services.Zones).Single();
        var uncast = (Permanent)_game.Place(Alice, roomName, ZoneType.Exile);
        await _game.EnterAsync(Alice, uncast);

        foreach (var locked in new[] { battlefieldCopy, uncast })
        {
            locked.Zone.Should().Be(ZoneType.Battlefield);
            locked.UnlockedDoors.Should().Be(FaceSelection.Neither);
            locked.GetEffectiveManaValue().Should().Be(0);
            locked.IsTapped.Should().BeFalse("a Room that enters without a cast door does not qualify (CR 709.5d)");
        }

        foreach (var entrant in new[] { room, spellCopy })
        {
            entrant.UnlockedDoors.Should().Be(door == 0 ? FaceSelection.Front : FaceSelection.Back);
            entrant.GetEffectiveManaValue().Should().Be(manaValue);
            entrant.IsTapped.Should().BeTrue("the chosen door is unlocked for the Snow entry check (CR 614.12, 709.5d)");
        }
    }

    private void StripAbilitiesFromExpensiveEnchantments()
    {
        var source = OnBattlefield(CardDefinition.Artifact("Fixture Banner", "{2}").Build());
        var affected = ObjectFilter.Is(CardType.Enchantment) & ObjectFilter.PermanentManaValueAtLeast(4);
        _game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(source, affected));
    }

    [Fact]
    public void AStaticOfTwoPowerAndToughnessChanges_IsRefused()
    {
        var definition = Wing(new LayerPart.PtModify(PtFormula.Of(1, 1)), new LayerPart.PtModify(PtFormula.Of(2, 2)));

        var build = () => DefinitionBuild.Build(definition, Alice);

        build.Should().Throw<NotSupportedException>().WithMessage("*only one power and toughness change and one ability change*");
    }

    /// <summary>#3890 — a group defined by an ability that is itself being given has no layer order here (CR 613.8):
    /// refused, not built to give the wrong answer.</summary>
    [Fact]
    public void AStaticOfKeywords_ForAGroupDefinedByAKeyword_IsRefused()
    {
        var definition = CardDefinition.Artifact("Fixture Banner of Flyers", "{2}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.HasKeyword("Flying")), Keywords("Lifelink"))))
            .Build();

        var build = () => DefinitionBuild.Build(definition, Alice);

        build.Should().Throw<NotSupportedException>().WithMessage("*selector that reads abilities*#3890*");
    }

    [Theory]
    [InlineData("Dethrone")]  // a triggered keyword outside the static grant set
    [InlineData("Equip")]     // not a marker of its own
    public void AStaticOfAKeywordThatNeedsMoreThanItsMarker_IsRefused(string keyword)
    {
        var definition = Wing(Keywords(keyword));

        var build = () => DefinitionBuild.Build(definition, Alice);

        build.Should().Throw<NotSupportedException>().WithMessage("*only a supported keyword or protection*");
    }

    [Fact]
    public async Task AStaticMeleeGrantBuildsTheBearersTrigger()
    {
        var bear = Bear();
        var wing = OnBattlefield(Wing(Keywords("Melee")));

        await Equip(wing, bear);

        bear.Abilities.OfType<TriggeredAbility>().Should().ContainSingle(trigger =>
            trigger.KeywordName == "Melee" && trigger.Source == bear);
    }

    [Fact]
    public void AStaticOfAnAddedAbilityThatIsNoKeyword_IsRefused()
    {
        var definition = Wing(new LayerPart.Abilities(AbilityChange.Add(new AbilityDef.Activated("{T}: Add {G}."))));

        var build = () => DefinitionBuild.Build(definition, Alice);

        build.Should().Throw<NotSupportedException>().WithMessage("*one quoted trigger or activation has a static ability frame*");
    }

    [Fact]
    public void AStaticOfAKeywordWithANumber_IsRefused()
    {
        var definition = Wing(new LayerPart.Abilities(AbilityChange.Add(new AbilityDef.Keyword("Toxic") { Value = 1 })));

        var build = () => DefinitionBuild.Build(definition, Alice);

        build.Should().Throw<NotSupportedException>().WithMessage("*only a supported keyword or protection*");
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
