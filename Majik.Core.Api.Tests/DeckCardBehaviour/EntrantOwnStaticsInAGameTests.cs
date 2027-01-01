using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed partial class EntrantOwnStaticsInAGameTests
{
    private const string Grumgully = "Grumgully, the Generous";
    private const string Priest = "Containment Priest";
    private const string Goddric = "Goddric, Cloaked Reveler";

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task GoddricIsNonHumanForGrumgullyOnlyWhenCelebrationAlreadyHolds(int seats, bool celebrate)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        await game.EnterAsync(game.Alice, Grumgully);
        if (celebrate) await game.EnterAsync(game.Alice, "Grizzly Bears");

        var entrant = (Permanent)await game.EnterAsync(game.Alice, Goddric);

        entrant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(celebrate ? 1 : 0);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    public async Task GrumgullyAndPriestRecheckAnEntrantAfterEachReplacement(int seats, int first)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, Grumgully);
        game.Place(game.Bob, Priest);
        var condition = !ObjectFilter.HasCounters(CounterType.PlusOnePlusOne);
        var entrant = (Permanent)DefinitionBuild.Build(Animator(condition), game.Alice);
        game.Script(game.Alice).QueueReplacementOrder(first);

        await game.EnterAsync(game.Alice, entrant);

        var choice = game.Script(game.Alice).ReplacementOrdersAsked.Should().ContainSingle().Subject;
        var priestFirst = choice[first].Contains(Priest, StringComparison.Ordinal);
        entrant.Zone.Should().Be(priestFirst ? ZoneType.Exile : ZoneType.Battlefield);
        entrant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(priestFirst ? 0 : 1);
        entrant.IsEffectivelyCreature().Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheProspectiveControllerSuppliesTheStaticCondition(bool tapped)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Priest);
        game.Place(game.Bob, "Forest");
        var condition = ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Forest)) & ObjectFilter.Tapped;
        var entrant = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(Animator(condition), game.Alice), ZoneType.Hand);
        await game.Services.Zones.MoveCardAsync(entrant, ZoneType.Hand, ZoneType.Battlefield,
            ResolutionContext.For(game.Bob, null, game.Context(game.Bob), null), game.Bob, entersTapped: tapped);

        entrant.Zone.Should().Be(tapped ? ZoneType.Exile : ZoneType.Battlefield);
    }

    [Fact]
    public void RevisedAndSimultaneousEntriesReuseOnlyTheCurrentBattlefieldRows()
    {
        using var game = new TestGame();
        var definition = Animator(ObjectFilter.Tapped);
        var entrant = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var other = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.Place(game.Bob, "Forest");
        using var scope = game.Game.EnterScope();
        var work = new EntryWork();
        game.Services.Effects.EntryWork = work;
        var move = new ZoneMoveIntent(entrant, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

        LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Types)!.Types.Should().NotContain(CardType.Creature);
        LegacyBoard.EntryCharacteristics(move with { EntersTapped = true }, CharacteristicSet.Types)!
            .Types.Should().Contain(CardType.Creature);
        LegacyBoard.EntryCharacteristics(move with { Card = other }, CharacteristicSet.Types)!
            .Types.Should().NotContain(CardType.Creature);
        work.BoardCaptures.Should().Be(1);

        game.Place(game.Bob, "Island");
        LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Types)!.Types.Should().NotContain(CardType.Creature);
        work.BoardCaptures.Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFirstDayboundPermanentMakesItDayDuringEntry(bool granted)
    {
        using var game = new TestGame();
        var creature = CardDefinition.Creature("Daybound Fixture", "{2}", 2, 2);
        if (granted)
        {
            // The arriving body gets the keyword only in layer 6.
            var grant = CardDefinition.Creature("Keyword Source", "{2}", 2, 2)
                .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                    Selector.Permanents(ObjectFilter.Is(CardType.Artifact)),
                    new LayerPart.Abilities(AbilityChange.AddKeywords(Keywords.DayboundNightbound.DayboundKeyword,
                        Keywords.SpeedRules.Start))))).Build();
            game.Place(game.Alice, DefinitionBuild.Build(grant, game.Alice));
        }
        game.Game.DayNight.IsNeither.Should().BeTrue();

        var entrant = granted ? new Artifact("Keyword Recipient", "{2}")
            : (Permanent)DefinitionBuild.Build(creature.WithAbility(
                new PrintedTransformCreatureFaces.PrintedMarker(new("Daybound", null, null))).Build(), game.Alice);
        await game.EnterAsync(game.Alice, entrant);
        game.Game.DayNight.Designation.Should().Be(Majik.Core.Game.DayNightDesignation.Day);
        if (granted)
        {
            await game.ResolveAsync();
            game.Alice.Speed.Should().Be(1);
        }
    }

    [Fact]
    public async Task BecomingACopyAsItEntersCarriesTheCopiedStatic()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Grumgully);
        var forest = ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Forest));
        var original = (Permanent)await game.EnterAsync(game.Alice, DefinitionBuild.Build(Animator(forest), game.Alice));
        original.IsEffectivelyCreature().Should().BeFalse();
        game.Place(game.Alice, "Forest");
        var copy = game.Place(game.Alice, "Sculpting Steel", ZoneType.Hand);
        game.AddMana(game.Alice, "3");
        game.Script(game.Alice).QueueFromPile(original);

        (await game.CastAsync(game.Alice, copy)).Should().BeTrue();
        await game.ResolveAsync();

        var permanent = (Permanent)copy;
        permanent.Zone.Should().Be(ZoneType.Battlefield);
        permanent.IsEffectivelyCreature().Should().BeTrue();
        permanent.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);

        var token = TokenFactory.CreateCopies(original, game.Alice, except: new CopyExceptions(AddKeywords: ["Haste"])).Single();
        token.IsToken.Should().BeTrue();
        token.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        token.HasEffectiveKeyword("Haste").Should().BeTrue();
    }

    [Fact]
    public async Task OnlyTheEnteringFaceContributesStaticAbilities()
    {
        using var game = new TestGame();
        var front = CardDefinition.Creature("Entry Face Front", "{2}", 2, 2)
            .WithAbility(new PrintedTransformCreatureFaces.PrintedMarker(new("Daybound", null, null))).Build().Faces[0];
        var back = CardDefinition.Creature("Entry Face Back", "", 2, 2)
            .WithAbility(new PrintedTransformCreatureFaces.PrintedMarker(new("Nightbound", null, null)))
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source,
                new LayerPart.Abilities(AbilityChange.AddKeywords("Flying"))))).Build().Faces[0];
        var definition = new CardDefinition(front.Printed.Name, Layout.Transform, Seq.Of(front, back));
        var card = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        var move = new ZoneMoveIntent(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

        LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Abilities).Should().BeNull();
        var projected = LegacyBoard.EntryCharacteristics(move with { EntersTransformed = true }, CharacteristicSet.Abilities);
        (projected?.HasKeyword("Flying")).Should().BeTrue();

        game.Game.DayNight.BecomeNight();
        await game.Services.Zones.MoveCardAsync(card, ZoneType.Hand, ZoneType.Battlefield,
            ResolutionContext.For(game.Alice, null, game.Context(game.Alice), null), game.Alice);
        card.MdfcState!.IsBackFace.Should().BeTrue();
        card.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    [Fact]
    public async Task TheLandInItsOwnGroupEntersAsAForestWithItsOwnColorsAndKeyword()
    {
        using var game = new TestGame();
        ManaColor[] colors = [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];
        var definition = CardDefinition.Land("Entry Forest Fixture")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Land)),
                new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Forest])))))
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source,
                new LayerPart.Color(ColorChange.Set(colors)))))
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source,
                new LayerPart.Abilities(AbilityChange.AddKeywords("Flying"))))).Build();
        var land = (Permanent)DefinitionBuild.Build(definition, game.Alice);
        using var scope = game.Game.EnterScope();
        var projected = LegacyBoard.EntryCharacteristics(
            new ZoneMoveIntent(land, ZoneType.Hand, ZoneType.Battlefield, game.Alice),
            CharacteristicSet.Colors | CharacteristicSet.Abilities);
        projected.Should().NotBeNull();
        projected!.Colors.Should().BeEquivalentTo(colors);
        projected.HasKeyword("Flying").Should().BeTrue();

        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, land) && move.EntersWithSubtype(CardSubtype.Forest),
            (move, _) => move with { EntersTapped = true }));
        await game.EnterAsync(game.Alice, land);
        land.IsTapped.Should().BeTrue();
        game.Services.Effects.EffectiveSubtypes(land).Should().Contain(CardSubtype.Forest);
    }

    [Fact]
    public async Task AnEntryReplacementSeesTheMenaceFromCountersAlreadyOnTheProposedHagra()
    {
        using var game = new TestGame();
        var snake = (Permanent)game.Place(game.Alice, "Hagra Constrictor", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, snake) && move.PlusOneCountersOnEnter == 2
                && LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Abilities)?.HasKeyword("Menace") == true,
            (move, _) => move with { EntersTapped = true }));

        await game.EnterAsync(game.Alice, snake);

        snake.IsTapped.Should().BeTrue();
        snake.HasEffectiveKeyword("Menace").Should().BeTrue();
    }

    [Fact]
    public async Task AGroupStaticDoesNotApplyToAnotherEntrantInTheSameMove()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Grumgully);
        var animator = (Permanent)game.Place(game.Alice,
            DefinitionBuild.Build(Animator(ObjectFilter.Any, group: true), game.Alice), ZoneType.Hand);
        var ring = (Permanent)game.Place(game.Alice, "Sol Ring", ZoneType.Hand);

        await game.Services.Zones.MoveCardsToAsync([new(animator, ZoneType.Battlefield), new(ring, ZoneType.Battlefield)],
            ResolutionContext.For(game.Alice, null, game.Context(game.Alice), null));

        ring.IsEffectivelyCreature().Should().BeTrue();
        ring.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        animator.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    [Fact]
    public async Task AStationSymbolCanGiveItsEntrantAnEntryKeyword()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Artifact("Entry Keyword Fixture", "{2}")
            .WithSubtypes(CardSubtype.Spacecraft)
            .WithStationSymbol(1, new StationCreature(2, 2), new AbilityDef.Keyword("Riot")).Build();
        var card = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);

        await game.Services.Zones.MoveCardAsync(card, ZoneType.Hand, ZoneType.Battlefield,
            ResolutionContext.For(game.Alice, null, game.Context(game.Alice), null),
            game.Alice, entersWith: (CounterType.Charge, 1));

        card.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        card.GetEffectivePower().Should().Be(3);
    }

    [Fact]
    public void AStaticAlreadyRegisteredForTheObjectIsReadOnce()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Entry Bonus Fixture", "{2}", 2, 2)
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source,
                new LayerPart.PtModify(PtFormula.Of(1, 1))))).Build();
        var card = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        using var scope = game.Game.EnterScope();
        var move = new ZoneMoveIntent(card, ZoneType.Battlefield, ZoneType.Battlefield, game.Alice);

        (LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Power)?.Power).Should().Be(3);
    }

    [Fact]
    public async Task AnEntryWithLevelCountersUsesItsLevelBand()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Entry Level Fixture", "{2}", 2, 2)
            .WithAbility(new LevelBandActivation(new PtEffects.Band(2, 4, 4, 5), default)).Build();
        var card = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        var move = new ZoneMoveIntent(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice)
            .WithExtraCounter(CounterType.Level, 2);
        (LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Power)?.Power).Should().Be(4);

        await game.Services.Zones.MoveCardAsync(card, ZoneType.Hand, ZoneType.Battlefield,
            ResolutionContext.For(game.Alice, null, game.Context(game.Alice), null), game.Alice, entersWith: (CounterType.Level, 2));
        card.GetEffectivePower().Should().Be(4);
    }

    private static CardDefinition Animator(ObjectFilter condition, bool group = false) =>
        CardDefinition.Artifact("Entry Animation Fixture", "{2}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.Permanents((group ? ObjectFilter.Any : !ObjectFilter.Other)
                    & ObjectFilter.Is(CardType.Artifact) & ObjectFilter.YouControl & condition),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
                new LayerPart.PtSet(PtFormula.Of(2, 2)))))
            .Build();
}
