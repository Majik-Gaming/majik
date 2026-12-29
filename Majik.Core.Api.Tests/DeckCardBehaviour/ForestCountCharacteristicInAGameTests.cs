using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ForestCountCharacteristicFamily.FamilyName)]
public sealed class ForestCountCharacteristicInAGameTests
{
    private const string Elder = "Dungrove Elder";
    private const string Wildcats = "Uktabi Wildcats";

    public static bool Selects(CardEntity card) => card.Name is Elder or Wildcats;

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlaySize);

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    [Fact]
    public void TheSizeInHandCountsNonbasicForestsAndIgnoresOpponentsLands()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Stomping Ground");
        game.Place(game.Alice, "Wastes");
        game.Place(game.Bob, "Forest");
        var elder = (Creature)game.Place(game.Alice, Elder, ZoneType.Hand);

        Assert.Equal((2, 2), elder.CardPowerAndToughness());
    }

    [Fact]
    public void TheSizeFollowsEffectiveForestSubtypeAndControl()
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        var alice = game.Alice;
        var fourth = game.Game.PlayersAsSetUp[3];
        game.Place(alice, "Forest");
        game.Place(fourth, "Forest");
        var dual = (Permanent)game.Place(fourth, "Stomping Ground");
        var wastes = (Permanent)game.Place(alice, "Wastes");
        var elder = (Creature)game.Place(alice, Elder);

        Assert.Equal((1, 1), BoardSize(elder));
        game.Services.Effects.Register(TypeEffects.AddSubtype(wastes, CardSubtype.Forest));
        Assert.Equal((2, 2), BoardSize(elder));
        game.Services.Effects.Register(ControlEffects.Gain(elder, fourth));
        Assert.Equal((2, 2), BoardSize(elder));
        game.Services.Effects.Register(ControlEffects.Gain(wastes, fourth));
        Assert.Equal((3, 3), BoardSize(elder));
        game.Leave(wastes, ZoneType.Exile);
        Assert.Equal((2, 2), BoardSize(elder));
        game.Services.Effects.Register(TypeEffects.SetLandTypes(dual, Selector.Source, [CardSubtype.Mountain]));
        Assert.Equal((1, 1), BoardSize(elder));
    }

    [Fact]
    public async Task ThePrintedCreatureWorksThroughTheHandStackBattlefieldAndExile()
    {
        using var game = new TestGame(playersGame: true);
        var alice = game.Alice;
        game.Place(alice, "Forest");
        game.Place(alice, "Stomping Ground");
        var borrowed = (Permanent)game.Place(game.Bob, "Forest");
        var elder = (Creature)game.Place(alice, Elder, ZoneType.Hand);
        Assert.Equal("{2}{G}", PrintedCharacteristics.Brace(elder.ManaCost));
        Assert.Contains(CardType.Creature, elder.PrintedCardTypes);
        Assert.Equal(new[] { CardSubtype.Treefolk }, elder.PrintedSubtypes);
        Assert.Equal((2, 2), elder.CardPowerAndToughness());
        game.AddMana(alice, "{2}{G}");
        Assert.True(await game.CastAsync(alice, elder));
        Assert.Equal(ZoneType.Stack, elder.Zone);
        Assert.Equal((2, 2), elder.CardPowerAndToughness());

        game.Services.Effects.Register(ControlEffects.Gain(borrowed, alice));
        Assert.Equal((3, 3), elder.CardPowerAndToughness());
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, elder.Zone);
        Assert.Equal((3, 3), BoardSize(elder));

        game.Leave(elder, ZoneType.Exile);
        Assert.Equal((3, 3), elder.CardPowerAndToughness());
    }

    [Fact]
    public async Task ASpellCopyAndAForkCountTheirOwnForests()
    {
        using var game = new TestGame();
        var elder = (Creature)game.Place(game.Alice, Elder, ZoneType.Hand);
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Forest");
        game.Place(game.Bob, "Stomping Ground");
        game.Game.ObserveCard = (card, zone) => CardObservation.Capture(game.Game, card, zone);
        game.AddMana(game.Alice, "{2}{G}");
        Assert.True(await game.CastAsync(game.Alice, elder));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        var copySpell = Assert.IsType<StackSpell>(game.Services.Stack.Top);
        Assert.IsType<CardObservation>(copySpell.CopiedAppearance);
        var shown = StateSnapshotter.SnapshotStackObjectCore(copySpell, game.Bob).Card!;
        Assert.Equal((2, 2), (shown.Power, shown.Toughness));
        Assert.Equal((1, 1), elder.CardPowerAndToughness());
        game.Place(game.Bob, "Forest");
        shown = StateSnapshotter.SnapshotStackObjectCore(copySpell, game.Alice).Card!;
        Assert.Equal((3, 3), (shown.Power, shown.Toughness));
        await game.ResolveAsync();
        var token = Assert.Single(game.Bob.Zones.Battlefield.CardsView.OfType<Creature>());
        Assert.Equal((3, 3), BoardSize(token));
        Assert.True(token.HasEffectiveKeyword("Hexproof"));

        var fork = SandboxGame.From(game.Players, new GameRandom(291), _ => new ScriptedAgent(),
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var copiedToken = Assert.IsType<Creature>(fork.State.CardMap[token.InstanceId]);
        Assert.Equal((3, 3), BoardSize(copiedToken));
        fork.Game.Services.Effects.Register(ControlEffects.Gain(copiedToken, fork.State.PlayerFor(game.Alice)));
        Assert.Equal((1, 1), BoardSize(copiedToken));
        Assert.Equal((3, 3), BoardSize(token));
    }

    [Fact]
    public void AbilityLossHappensBeforeLayerSevenAndBaseSettingHappensAfterTheCda()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Stomping Ground");
        var elder = (Creature)game.Place(game.Alice, Elder);
        elder.Counters.Add(CounterType.PlusOnePlusOne, 1);
        Assert.Equal((3, 3), BoardSize(elder));
        game.Services.Effects.Register(AbilityEffects.LoseAll(elder));
        Assert.Equal((1, 1), BoardSize(elder));
        Assert.False(elder.HasEffectiveKeyword("Hexproof"));

        var other = (Creature)game.Place(game.Bob, Elder);
        game.Place(game.Bob, "Forest");
        other.Counters.Add(CounterType.PlusOnePlusOne, 1);
        game.Services.Effects.Register(PtEffects.BecomesPt(other, 4, 5));
        Assert.Equal((5, 6), BoardSize(other));
    }

    [Fact]
    [Validates(Elder, 1)]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task StandaloneHexproofRefusesAnOpponentAndAllowsItsController()
    {
        using var game = new TestGame();
        var elder = (Creature)game.Place(game.Alice, Elder);
        game.Place(game.Alice, "Forest");
        var shock = game.Place(game.Bob, "Shock", ZoneType.Hand);
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "{R}");
        Assert.False(await game.CastAsync(game.Bob, shock, elder));
        Assert.Equal(ZoneType.Hand, shock.Zone);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{G}");
        Assert.True(await game.CastAsync(game.Alice, growth, elder));
        await game.ResolveAsync();
        Assert.Equal((4, 4), BoardSize(elder));
    }

    [Fact]
    public void TheSameCharacteristicCountsTypedElvesForAnIndependentCreature()
    {
        using var game = new TestGame();
        var definition = CardDefinition.CreatureWithTwoStars("Forest Test Elf", "{G}")
            .WithSubtype(CardSubtype.Elf)
            .WithAbility(new ControlledSubtypePowerToughnessDef(CardType.Creature, CardSubtype.Elf)).Build();
        var elf = (Creature)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Llanowar Elves");
        game.Place(game.Bob, "Llanowar Elves");

        Assert.Equal((2, 2), BoardSize(elf));
    }

    [Theory]
    [InlineData("{0}", "*", true)]
    [InlineData("{0}", "4", false)]
    [InlineData("As long as you control a creature, {0}", "*", false)]
    [InlineData("Choose one —\n• {0}", "*", false)]
    [InlineData("Station\n2+ | {0}", "*", false)]
    [InlineData("This creature has “\n{0}\n”", "*", false)]
    public void TheReaderRequiresBothStarsAndOneOrdinaryParagraph(string paragraph, string toughness, bool supported)
    {
        var original = EmbeddedCardRepository.Shared.GetByName(Elder)!;
        var line = PrintedLines.Of(original).Single(line => line.Number == 2).RecordText;
        var card = new CardEntity
        {
            Name = Elder, Layout = "normal", TypeLine = original.TypeLine, Power = "*", Toughness = toughness,
            OracleText = string.Format(paragraph, line),
        };

        var reading = new ForestCountCharacteristicFamily().Read(card, line);

        Assert.Equal(supported, reading is not null);
    }

    [Theory]
    [InlineData("Kalonian Twingrove", true, false)]
    [InlineData(Wildcats, true, true)]
    [InlineData("Dauntless Dourbark", false, false)]
    public void IndependentForestCardsGetOnlyTheSupportedParagraph(string name, bool hasSizeReading, bool complete)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new ForestCountCharacteristicFamily();

        Assert.Equal(hasSizeReading, PrintedLines.Of(card).Any(line => family.Read(card, line.RecordText) is not null));
        Assert.Equal(complete, DefinitionGenerator.Generate(card).Card is not null);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheWildcatsCountOnlyTheirControllersForests(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        await PlaySize(Wildcats);
    }

    private static async Task PlaySize(string name)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Forest");
        var forest = game.Place(game.Alice, "Stomping Ground");
        game.Place(game.Alice, "Forest");
        var creature = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        Assert.Equal((2, 2), creature.CardPowerAndToughness());

        game.AddMana(game.Alice, EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!);
        Assert.True(await game.CastAsync(game.Alice, creature));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal((2, 2), BoardSize(creature));

        game.Leave(forest, ZoneType.Graveyard);
        Assert.Equal((1, 1), BoardSize(creature));
    }

    [Theory]
    [InlineData("Machine God's Effigy")]
    [InlineData("Imposter Mech")]
    public async Task AnArtifactCopyAndItsNextCopyKeepTheDefiningAbilityWithoutCurrentSize(string copier)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Forest");
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Stomping Ground");
        var elder = game.Place(game.Bob, Elder);

        game.Script(game.Alice).QueueFromPile(elder);
        var first = (Permanent)await game.EnterAsync(game.Alice, copier);
        game.Script(game.Alice).QueueFromPile(first);
        var second = (Permanent)await game.EnterAsync(game.Alice, "Sculpting Steel");
        AssertNoncreatureElder(first);
        AssertNoncreatureElder(second);

        var effects = game.Services.Effects;
        var firstAnimation = TypeEffects.AddType(first, CardType.Creature);
        var secondAnimation = TypeEffects.AddType(second, CardType.Creature);
        effects.Register(firstAnimation);
        effects.Register(secondAnimation);
        Assert.Equal((2, 2), first.CurrentCreatureBody());
        Assert.Equal((2, 2), second.CurrentCreatureBody());

        effects.Register(ControlEffects.Gain(second, game.Bob));
        Assert.Equal((1, 1), second.CurrentCreatureBody());
        game.Place(game.Alice, "Forest");
        Assert.Equal((3, 3), first.CurrentCreatureBody());
        Assert.Equal((1, 1), second.CurrentCreatureBody());

        effects.Unregister(firstAnimation);
        effects.Unregister(secondAnimation);
        AssertNoncreatureElder(first);
        AssertNoncreatureElder(second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFixedSizeCopyAndItsNextCopyOmitOnlyTheSizeDefiningAbility(bool token)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Forest");
        var elder = (Creature)game.Place(game.Alice, Elder);
        var except = new CopyExceptions(PowerToughness: (4, 4));
        var fixedCopy = token
            ? Assert.IsAssignableFrom<Creature>(Assert.Single(TokenFactory.CreateCopies(elder, game.Alice, except: except)))
            : (Creature)game.Place(game.Alice, "Grizzly Bears");
        if (!token) CopyEffects.RegisterCopy(game.Services.Effects, fixedCopy, elder, except: except);

        var next = (Creature)game.Place(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, next, fixedCopy);
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Stomping Ground");
        game.Place(game.Bob, "Forest");

        Assert.Equal((3, 3), BoardSize(elder));
        AssertFixedElder(fixedCopy);
        AssertFixedElder(next);
        Assert.Contains(Assert.Single(SelectedFaces.Physical(elder)!.Faces).Abilities,
            ability => ability is ControlledSubtypePowerToughnessDef);

        var departed = fixedCopy.Ref;
        game.Leave(fixedCopy, ZoneType.Exile);
        var last = CopyEffects.CopiableValuesOf(fixedCopy, sourceObject: departed).Spec;
        Assert.Null(last.DefinedPowerToughness);
        Assert.Equal((4, 4), (last.Values.Power, last.Values.Toughness));
        AssertFixedElder(next);
        if (!token)
        {
            game.Services.Zones.MoveCard(fixedCopy, ZoneType.Exile, ZoneType.Battlefield);
            Assert.NotEqual(departed, fixedCopy.Ref);
            Assert.Equal("Grizzly Bears", fixedCopy.GetEffectiveName());
            Assert.Equal((2, 2), BoardSize(fixedCopy));
            Assert.False(fixedCopy.HasEffectiveKeyword("Hexproof"));
        }
    }

    [Fact]
    public async Task SuperiorSpiderManEntersAsAFixedElderAndKeepsTheOtherCharacteristics()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, Elder, ZoneType.Graveyard);
        var copy = Assert.IsAssignableFrom<Creature>(await game.EnterAsync(game.Alice, "Superior Spider-Man"));
        game.Place(game.Alice, "Stomping Ground");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, copy.Zone);
        Assert.Equal("Superior Spider-Man", copy.GetEffectiveName());
        Assert.Equal((4, 4), BoardSize(copy));
        Assert.True(copy.HasEffectiveKeyword("Hexproof"));
        foreach (var subtype in new[] { CardSubtype.Treefolk, CardSubtype.Spider, CardSubtype.Human, CardSubtype.Hero })
            Assert.Contains(subtype, copy.GetEffectiveSubtypes());
        Assert.Null(CopyEffects.CopiableValuesOf(copy).Spec.DefinedPowerToughness);
    }

    [Fact]
    public void APrintedFixedCreatureCannotCarryACharacteristicDefiningSizeFrame()
    {
        using var game = new TestGame();
        var invalid = CardDefinition.Creature("Invalid fixed Forest creature", "{G}", 4, 4)
            .WithAbility(new ControlledSubtypePowerToughnessDef(CardType.Land, CardSubtype.Forest)).Build();

        var failure = Assert.Throws<NotSupportedException>(() => DefinitionBuild.Build(invalid, game.Alice));

        Assert.Contains("with the stars it supplies", failure.Message);
    }

    [Fact]
    public void APrintedNoncreatureWithTwoStarsCannotCarryTheCreatureSizeFrame()
    {
        using var game = new TestGame();
        var creature = CardDefinition.CreatureWithTwoStars("Invalid Forest artifact", "{G}")
            .WithAbility(new ControlledSubtypePowerToughnessDef(CardType.Land, CardSubtype.Forest)).Build();
        var front = creature.Faces[0];
        var artifact = new FaceDef(front.Printed with { Types = Seq.Of(CardType.Artifact) }, front.Abilities);
        var invalid = new CardDefinition(creature.Name, Layout.Normal, Seq.Of(artifact));

        var failure = Assert.Throws<NotSupportedException>(() => DefinitionBuild.Build(invalid, game.Alice));
        Assert.Contains("with the stars it supplies", failure.Message);
    }

    private static void AssertNoncreatureElder(Permanent copy)
    {
        Assert.Equal(Elder, copy.GetEffectiveName());
        Assert.Equal(new[] { CardType.Artifact }, CurrentCharacteristics.Types(copy));
        Assert.True(copy.HasEffectiveKeyword("Hexproof"));
        var visible = StateSnapshotter.SnapshotCard(copy);
        Assert.Null(visible.Power);
        Assert.Null(visible.Toughness);

        var spec = CopyEffects.CopiableValuesOf(copy).Spec;
        Assert.NotNull(spec.DefinedPowerToughness);
        var face = Assert.Single(Assert.IsType<SelectedFaces>(spec.Faces).Faces);
        Assert.Contains(face.Abilities, ability => ability is ControlledSubtypePowerToughnessDef);
    }

    private static void AssertFixedElder(Creature creature)
    {
        Assert.Equal(Elder, creature.GetEffectiveName());
        Assert.True(creature.HasEffectiveKeyword("Hexproof"));
        Assert.Contains(CardSubtype.Treefolk, creature.GetEffectiveSubtypes());
        Assert.Equal((4, 4), BoardSize(creature));
        var spec = CopyEffects.CopiableValuesOf(creature).Spec;
        Assert.Equal("{2}{G}", PrintedCharacteristics.Brace(spec.Values.ManaCost));
        Assert.Contains(Majik.Core.ValueObjects.ManaColor.Green, spec.Values.Colors);
        Assert.Null(spec.DefinedPowerToughness);
        var face = Assert.Single(Assert.IsType<SelectedFaces>(spec.Faces).Faces);
        Assert.DoesNotContain(face.Abilities, ability => ability is ControlledSubtypePowerToughnessDef);
    }

    private static (int Power, int Toughness) BoardSize(Creature creature) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness());
}
