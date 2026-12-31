using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Effects;
using Majik.Core.Tokens;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>
/// L5 (#4623) � <see cref="DefinitionBuild.Build(CardDefinition, Player)"/>: the one path from a
/// definition to a card, what it makes, what it refuses and what it shares.
/// </summary>
public class DefinitionBuildTests
{
    private readonly TestGame _game = new();
    private Player Alice => _game.Alice;

    private static readonly CardDefinition Firebreather = CardDefinition.Creature("Fixture Firebreather", "{2}{R}", 2, 2)
        .WithKeyword("Defender")
        .Activated(static c => c.Mana("{R}"), static t => { },
            EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(0)));

    // ---- what a built card is ----

    [Fact]
    public void ACardIsWhollyItsDefinition_PrintedLineZero_AKeywordMarker_AndOneAbilityPerFrame()
    {
        var card = (Creature)DefinitionBuild.Build(Firebreather, Alice);

        card.Name.Should().Be("Fixture Firebreather");
        card.ManaCost.Should().Be("{2}{R}");
        card.BasePower.Should().Be(2);
        card.Owner.Should().BeSameAs(Alice);
        card.Controller.Should().BeSameAs(Alice);
        card.Definition.Should().BeSameAs(Firebreather);
        card.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword).Should().Equal("Defender");

        // The runtime abilities carry the records they were made from, and there is no other.
        var frames = card.Abilities.OfType<ActivatedAbility>().Select(a => a.Definition).ToList();
        frames.Should().Equal(Firebreather.Faces[0].Abilities.OfType<FrameDef>());
        card.Abilities.Should().HaveCount(2, "the keyword and the activated ability");
    }

    // ---- fails closed ----

    [Theory]
    [InlineData(Layout.Prepare)]
    [InlineData(Layout.ReversibleCard)]
    [InlineData(Layout.Mutate)]
    public void ALayoutOtherThanNormal_IsRefusedWithTheReason(Layout layout)
    {
        var face = Firebreather.Faces[0];
        var definition = new CardDefinition("Fixture Two Faced", layout, Seq.Of(face));

        var build = () => DefinitionBuild.Build(definition, Alice);

        build.Should().Throw<NotSupportedException>().WithMessage($"*{layout}*no handler*");
    }

    [Fact]
    public void ASplitDefinitionWithOneFace_IsRefusedWithTheFaceCount()
    {
        var definition = new CardDefinition("Fixture Split", Layout.Split, Seq.Of(Firebreather.Faces[0]));
        var build = () => DefinitionBuild.Build(definition, Alice);

        build.Should().Throw<NotSupportedException>().WithMessage("*Split needs 2 printed faces*");
    }

    [Fact]
    public void ANormalCardWithTwoFaces_IsRefused()
    {
        var face = Firebreather.Faces[0];
        var definition = new CardDefinition("Fixture Two Faced", Layout.Normal, Seq.Of(face, face));

        ((Action)(() => DefinitionBuild.Build(definition, Alice))).Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AKeywordThatIsMoreThanAMarker_AStaticAbility_AndAnAbilityWithNoFrame_AreRefused()
    {
        CardDefinition With(AbilityDef ability) => CardDefinition.Creature("Fixture Refused", "{1}", 1, 1).WithAbility(ability);

        ((Action)(() => DefinitionBuild.Build(With(new AbilityDef.Keyword("Ward") { Value = 2 }), Alice)))
            .Should().Throw<NotSupportedException>().WithMessage("*Ward*");
        ((Action)(() => DefinitionBuild.Build(With(new AbilityDef.Keyword("Flashback")), Alice)))
            .Should().Throw<NotSupportedException>().WithMessage("*Flashback*");
        ((Action)(() => DefinitionBuild.Build(
            With(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source, new LayerPart.Abilities(AbilityChange.AddKeywords("Dethrone"))))), Alice)))
            .Should().Throw<NotSupportedException>().WithMessage("*static*");
        ((Action)(() => DefinitionBuild.Build(With(new AbilityDef.Other("Anything")), Alice)))
            .Should().Throw<NotSupportedException>().WithMessage("*no frame*");
    }

    [Fact]
    public void AStaticKeywordOnTheSourceBuildsItsOwnTrigger()
    {
        var ability = new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source,
            new LayerPart.Abilities(AbilityChange.AddKeywords("Exalted"))));
        var definition = CardDefinition.Creature("Fixture Exalted", "{1}", 1, 1).WithAbility(ability).Build();
        var card = _game.Place(Alice, (Permanent)DefinitionBuild.Build(definition, Alice));
        card.Abilities.OfType<TriggeredAbility>().Should().ContainSingle(trigger =>
            trigger.KeywordName == "Exalted" && trigger.Source == card);
    }

    [Fact]
    public void BackupNeedsItsNumberedMarker_CreatureTarget_AndExactPrintedSuffix()
    {
        var marker = new AbilityDef.Keyword("Backup") { Value = 1 };
        var flying = new AbilityDef.Keyword("Flying");
        var effect = new EffectDef.Backup(1, Seq.Of<AbilityDef>(flying));
        var trigger = new TriggeredAbilityDef(new TriggerDef.EntersSelf(), effect, Seq.Of(TargetSpec.CreaturePermanent));

        void Refused(params AbilityDef[] abilities)
        {
            var builder = CardDefinition.Creature("Fixture Backup", "{2}", 2, 2);
            foreach (var ability in abilities) builder.WithAbility(ability);
            ((Action)(() => DefinitionBuild.Build(builder, Alice))).Should().Throw<NotSupportedException>().WithMessage("*Backup*");
        }

        Refused(marker);
        Refused(trigger, flying);
        Refused(marker with { Value = null }, trigger, flying);
        Refused(marker with { Value = 2 }, trigger, flying);
        Refused(marker, new TriggeredAbilityDef(trigger.When, effect), flying);
        Refused(marker, new TriggeredAbilityDef(new TriggerDef.YourStep(StateMachine.StepStateType.Upkeep), effect, trigger.Targets), flying);
        Refused(marker, trigger, new AbilityDef.Keyword("Reach"));
        Refused(marker, trigger, flying, new AbilityDef.Keyword("Reach"));

        var twice = CardDefinition.Creature("Fixture Backup", "{2}", 2, 2)
            .WithAbility(marker).WithAbility(trigger).WithAbility(marker).WithAbility(trigger).WithAbility(flying);
        DefinitionBuild.Build(twice, Alice).Abilities.OfType<TriggeredAbility>().Should().HaveCount(2);
    }

    [Fact]
    public void ARuntimeBoundSelectorOrTarget_IsRefused_ADefinitionIsDataSharedByEveryGame()
    {
        ((Action)(() => new Affected.Each(Selector.Objects([new object()])))).Should().Throw<ArgumentException>();
        ((Action)(() => new Affected.Each(Selector.Custom(static view => []))))
            .Should().Throw<ArgumentException>();
        ((Action)(() => new ActivatedAbilityDef(
            default, Seq.Of(TargetSpec.Among("target thing", [new object()])),
            new EffectDef.Sequence(Seq.Of<EffectDef>(
                EffectDef.Grant(new Affected.ThisObject(), "Flying"), EffectDef.Grant(new Affected.ThisObject(), "Reach"))),
            TimingDef.AnyTime))).Should().Throw<ArgumentException>();
        ((Action)(() => new SpellDef(
            Seq.Of(TargetSpec.Matching("target thing", static view => [])), EffectDef.Grant(new Affected.Target(0), "Flying"))))
            .Should().Throw<ArgumentException>();
    }

    // ---- what the printed line decides about the object (#5538) ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PrintedDevoid_MakesTheCardColourlessInEveryZone(bool twoFaced)
    {
        // CR 702.114a, 604.3: the ability defines the colour wherever the card is.
        var one = CardDefinition.Creature("Fixture Drone", "{2}{U}", 2, 2).WithKeyword("Devoid").Build();
        var definition = twoFaced
            ? new CardDefinition("Fixture Drone // Fixture Firebreather", Layout.ModalDfc, Seq.Of(one.Faces[0], Firebreather.Faces[0]))
            : one;
        var card = (Creature)DefinitionBuild.Build(definition, Alice);

        CardColors.GetColors(card).Should().BeEmpty();
        _game.Place(Alice, card, ZoneType.Hand);
        CardColors.GetColors(card).Should().BeEmpty();
        _game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield);
        card.GetEffectiveColors().Should().BeEmpty();
        TokenFactory.CreateCopies(card, Alice, 1, _game.Services.Zones).Single()
            .GetEffectiveColors().Should().BeEmpty("devoid is copied (CR 707.2)");
        var clone = (Permanent)_game.Place(Alice, "Grizzly Bears");
        CopyEffects.RegisterCopy(_game.Services.Effects, clone, card);
        clone.GetEffectiveColors().Should().BeEmpty("a copy effect copies it too");
    }

    [Theory]
    [InlineData("Ornithopter", typeof(Creature))]
    [InlineData("Dryad Arbor", typeof(Creature))]
    [InlineData("Courser of Kruphix", typeof(Creature))]
    [InlineData("Darksteel Citadel", typeof(Land))]
    [InlineData("Tarfire", typeof(Instant))]
    public void ACardOfSeveralTypes_IsTheObjectItsTypesNeed_AndHasThemAll(string name, Type kind)
    {
        var print = EmbeddedCardRepository.Shared.GetByName(name)!.Print;

        var card = (Card)DefinitionBuild.Build(print, Alice);

        card.Should().BeOfType(kind);
        card.CardTypes.Should().BeEquivalentTo(print.Faces[0].Printed.Types);
    }

    [Theory]
    [InlineData("Tarmogoyf", 0, 1)] // "*/1+*": the number beside the star stays.
    [InlineData("Titania, Gaea Incarnate", 0, 0)]
    public void APrintedStar_IsZeroUntilAnAbilityDefinesIt_AndAMissingStatIsRefused(string name, int power, int toughness)
    {
        // CR 208.2, 208.2a.
        var card = (Creature)DefinitionBuild.Build(EmbeddedCardRepository.Shared.GetByName(name)!.Print, Alice);
        (card.BasePower, card.BaseToughness).Should().Be((power, toughness));

        var ordinary = Firebreather.Faces[0];
        var missing = new CardDefinition("Fixture Firebreather", Layout.Normal,
            Seq.Of(new FaceDef(ordinary.Printed with { Power = null, PrintedPower = null }, ordinary.Abilities, ordinary.Spell)));
        ((Action)(() => DefinitionBuild.Build(missing, Alice))).Should().Throw<ArgumentException>().WithMessage("*power*");
    }

    [Fact]
    public void AMeldCard_IsRefusedWithoutThePairItBelongsTo_AndNoOtherCardHasOne()
    {
        var print = EmbeddedCardRepository.Shared.GetByName("Hanweir Garrison")!.Print;
        Action Building(Layout layout, MeldPair? pair) => () => DefinitionBuild.Build(
            new CardDefinition(print.Name, layout, print.Faces, print.DefinitionKey) { Meld = pair }, Alice);

        Building(Layout.Meld, print.Meld).Should().NotThrow();
        Building(Layout.Meld, null).Should().Throw<NotSupportedException>().WithMessage("Hanweir Garrison*meld pair*");
        Building(Layout.Meld, new MeldPair("Graf Rats", "Midnight Scavengers", "Chittering Host"))
            .Should().Throw<NotSupportedException>().WithMessage("Hanweir Garrison*meld pair*");
        Building(Layout.Normal, print.Meld).Should().Throw<NotSupportedException>().WithMessage("Hanweir Garrison*meld pair*");
    }

    // ---- the old routes refuse a definition card ----

    [Fact]
    public void EveryOldRoute_Refuses_ADefinitionCard()
    {
        var card = (Creature)DefinitionBuild.Build(Firebreather, Alice);
        var entity = new CardEntity { Name = card.Name, OracleText = "Defender" };

        ((Action)(() => KeywordBinder.Bind(card, entity, Alice))).Should().Throw<InvalidOperationException>().WithMessage("*definition card*");
        ((Action)(() => PrintedCastOptions.Record(card, card.Name, _game.Services.Cards))).Should().Throw<InvalidOperationException>();
        ((Action)(() => DefinitionRoute.Refuse(card, "any route"))).Should().Throw<InvalidOperationException>();
        var resolver = SpellDefinitionResolverFactory.Create(_game.Services.Cards)!;
        resolver(card, Alice, null).Should().BeNull("a creature has no spell ability; the old lookup by name is never asked");
    }

    // ---- shared and immutable ----

    [Fact]
    public async Task TheDefinitionIsSharedByTwoGamesAndByAGameAndItsClone_AndTheCloneActsOnItsOwnCard()
    {
        var card = (Creature)DefinitionBuild.Build(Firebreather, Alice);
        _game.Place(Alice, card);
        var other = new TestGame();
        var elsewhere = (Creature)DefinitionBuild.Build(Firebreather, other.Alice);
        elsewhere.Definition.Should().BeSameAs(card.Definition, "one instance for every game");

        var copy = GameBuilder.BuildCopy(_game.Game.Players);
        var cloned = (Creature)copy.Game.TryGet(card.Ref)!;
        cloned.Should().NotBeSameAs(card);
        cloned.Definition.Should().BeSameAs(Firebreather, "the copy shares the definition");
        var clonedAbility = cloned.Abilities.OfType<ActivatedAbility>().Single();
        clonedAbility.Definition.Should().BeSameAs(card.Abilities.OfType<ActivatedAbility>().Single().Definition,
            "each AbilityDef is the same instance");
        clonedAbility.Source.Should().BeSameAs(cloned);

        // The clone's ability acts on the clone's card and leaves the live game's alone.
        using (copy.Game.EnterScope())
            await clonedAbility.ResolveAsync(null, null);
        cloned.GetEffectivePower().Should().Be(3);
        card.GetEffectivePower().Should().Be(2, "the live game's card did not change");
    }
}
