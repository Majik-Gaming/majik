using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Plays the static entry replacement on each generated source that the family claims.</summary>
[PlaysFamily(AdditionalEntryCountersFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class AdditionalEntryCountersInAGameTests
{
    private const string Globe = "Dragonstorm Globe";
    private const string Dragon = "Glorybringer";
    private const string Changeling = "Woodland Changeling";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    private const string Arlinn = "Arlinn, Voice of the Pack";

    private const string Paragon = "Bramblewood Paragon";

    public static bool Selects(CardEntity card) => card.Name is Globe or Arlinn or Paragon;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => name switch
    {
        Globe => new AdditionalEntryCountersInAGameTests().DragonsEnterWithCountersBeforePriorityInAPlayersGame(2),
        Arlinn => new AdditionalEntryCountersInAGameTests().WolvesAndWerewolvesOfArlinnsControllerEnterWithOneCounter(2),
        Paragon => new AdditionalEntryCountersInAGameTests().OnlyOtherWarriorsGetTheCounterAndItsTrample(2),
        _ => throw new NotSupportedException(name),
    });

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyOtherWarriorsGetTheCounterAndItsTrample(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var source = (Permanent)await game.EnterAsync(game.Alice, Paragon);
        CountersOn(source).Should().Be(0, "CR 614.12: the replacement cannot affect its own entry");

        var entering = await game.EnterAsync(game.Alice, "Elvish Warrior");
        CountersOn(entering).Should().Be(1);
        ((Permanent)entering).HasEffectiveKeyword("Trample").Should().BeTrue();
        CountersOn(await game.EnterAsync(game.Alice, "Grizzly Bears")).Should().Be(0);
        foreach (var opponent in game.Players.Skip(1))
            CountersOn(await game.EnterAsync(opponent, "Elvish Warrior")).Should().Be(0);

        ScenarioKit.Leave(game, source);
        CountersOn(entering).Should().Be(1, "the counter already placed remains");
        ((Permanent)entering).HasEffectiveKeyword("Trample").Should().BeFalse();
        CountersOn(await game.EnterAsync(game.Alice, "Elvish Warrior")).Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DragonsEnterWithCountersBeforePriorityInAPlayersGame(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var you = game.Alice;
        var opponent = game.Players[^1];
        game.Place(you, "Lathliss, Dragon Queen");
        var globe = (Permanent)await Cast(game, you, Globe, "{3}");
        globe.Zone.Should().Be(ZoneType.Battlefield);
        globe.CardTypes.Should().Equal(CardType.Artifact);
        globe.ManaCost.Should().Be("{3}");
        you.ManaSpentOnSpellsThisTurn.Should().Be(3);
        var entries = new List<(string Name, Player? Controller, bool Token, int Counters)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.ArrivedCard is Creature creature)
                entries.Add((creature.Name, creature.Controller, creature.IsToken, CountersOn(creature)));
        });

        await Cast(game, you, Dragon, "{3}{R}{R}");
        var green = globe.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse("G"));
        (await game.ActAsync(you, new PriorityAction.ActivateManaAbility(globe, green))).Should().BeTrue();
        you.ManaPool.Green.Should().Be(1);
        globe.IsTapped.Should().BeTrue();
        await Cast(game, you, Changeling, "{1}");
        await Cast(game, you, "Grizzly Bears", "{1}{G}");
        game.SetTurn(opponent, turn: 2);
        await Cast(game, opponent, Dragon, "{3}{R}{R}");

        entries.Should().Equal((Dragon, you, false, 1), ("Dragon Token", you, true, 1),
            (Changeling, you, false, 1), ("Dragon Token", you, true, 1), ("Grizzly Bears", you, false, 0),
            (Dragon, opponent, false, 0));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WolvesAndWerewolvesOfArlinnsControllerEnterWithOneCounter(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var arlinn = (Permanent)await Cast(game, you, Arlinn, "{4}{G}{G}");

        CountersOn(await game.EnterAsync(you, "Young Wolf")).Should().Be(1);
        CountersOn(await game.EnterAsync(you, "Mondronen Shaman")).Should().Be(1, "a Werewolf");
        CountersOn(await game.EnterAsync(you, Changeling)).Should().Be(1, "a Wolf and a Werewolf gets one, not two");
        CountersOn(await game.EnterAsync(you, "Grizzly Bears")).Should().Be(0);
        CountersOn(await game.EnterAsync(opponent, "Young Wolf")).Should().Be(0);

        game.Services.Effects.Register(ControlEffects.Gain(arlinn, opponent));
        CountersOn(await game.EnterAsync(you, "Young Wolf")).Should().Be(0);
        CountersOn(await game.EnterAsync(opponent, "Young Wolf")).Should().Be(1);

        await game.Services.Zones.MoveCardsToAsync(
            [new(arlinn, ZoneType.Graveyard)], ResolutionContext.For(you, null, game.Context(you), null));
        CountersOn(await game.EnterAsync(opponent, "Young Wolf")).Should().Be(0);
    }

    [Fact]
    public async Task TheReplacementFollowsTheControllerAndEndsWhenGlobeLeaves()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var opponent = game.Players[^1];
        var globe = (Permanent)game.Place(you, Globe);
        CountersOn(await game.EnterAsync(you, Dragon)).Should().Be(1);

        game.Services.Effects.Register(ControlEffects.Gain(globe, opponent));

        globe.Controller.Should().BeSameAs(opponent);
        CountersOn(await game.EnterAsync(you, Dragon)).Should().Be(0);
        CountersOn(await game.EnterAsync(opponent, Dragon)).Should().Be(1);

        await Cast(game, you, "Naturalize", "{1}{G}", globe);

        globe.Zone.Should().Be(ZoneType.Graveyard);
        CountersOn(await game.EnterAsync(opponent, Dragon)).Should().Be(0);
    }

    [Fact]
    public async Task ACopyAndAnExistingGlobeAddToCountersOnEveryDragonInAGroupEntry()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var globe = game.Place(you, Globe);
        game.Script(you).QueueFromPile(globe);
        var copy = await Cast(game, you, "Sculpting Steel", "{3}");
        CardNames.Has(copy, Globe).Should().BeTrue();
        game.Place(you, "Doubling Season");
        var dragon = game.Place(you, Dragon, ZoneType.Graveyard);
        var changeling = game.Place(game.Bob, Changeling, ZoneType.Graveyard);

        await game.Services.Zones.MoveCardsToAsync(
            [new(dragon, ZoneType.Battlefield, you) { EntersWith = (CounterType.PlusOnePlusOne, 1) },
             new(changeling, ZoneType.Battlefield, you)], ResolutionContext.For(you, null, game.Context(you), null));

        CountersOn(dragon).Should().Be(6, "the printed placement and both Globe effects are doubled together");
        changeling.Owner.Should().BeSameAs(game.Bob);
        changeling.Controller.Should().BeSameAs(you);
        CountersOn(changeling).Should().Be(4);

        await Cast(game, you, "Naturalize", "{1}{G}", globe);
        CountersOn(await game.EnterAsync(you, Dragon)).Should().Be(2, "the copy keeps its own replacement");
    }

    [Fact]
    public async Task AGlobeEnteringInTheSameEventDoesNotChangeTheDragonsEntry()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var globe = game.Place(you, Globe, ZoneType.Graveyard);
        var dragon = game.Place(you, Dragon, ZoneType.Graveyard);

        await game.Services.Zones.MoveCardsToAsync(
            [new(globe, ZoneType.Battlefield, you), new(dragon, ZoneType.Battlefield, you)],
            ResolutionContext.For(you, null, game.Context(you), null));

        globe.Zone.Should().Be(ZoneType.Battlefield);
        dragon.Zone.Should().Be(ZoneType.Battlefield);
        CountersOn(dragon).Should().Be(0, "CR 614.12: the replacement must already exist");
        CountersOn(await game.EnterAsync(you, Dragon)).Should().Be(1);
    }

    [Fact]
    public async Task AKindredDragonQualifiesForTheSubtypeOnlyLine()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Globe);
        var reader = new AdditionalEntryCountersFamily();
        var reading = reader.Read(null, "Each Dragon creature you control enters with two additional +1/+1 counters on it.");
        reading.Should().NotBeNull();
        var creatureBonus = CardDefinition.Artifact("Creature entry bonus", "{1}")
            .WithAbility(Assert.Single(reader.Define(reading!)!.Value));
        var build = new CardBuildContext(you, null, game.Services);
        game.Place(you, DefinitionBuild.Build(creatureBonus, build));
        var kindred = CardDefinition.Artifact("Dragon reliquary", "{1}")
            .WithType(CardType.Kindred).WithSubtype(CardSubtype.Dragon);
        var artifact = await game.EnterAsync(you, DefinitionBuild.Build(kindred, build));

        CurrentCharacteristics.HasType(artifact, CardType.Creature).Should().BeFalse();
        CurrentCharacteristics.HasSubtype(artifact, CardSubtype.Dragon).Should().BeTrue();
        CountersOn(artifact).Should().Be(1);
        CountersOn(await game.EnterAsync(you, Dragon)).Should().Be(3);
        CountersOn(await game.EnterAsync(you, Changeling)).Should().Be(3);
    }

    [Fact]
    public async Task AdditionalCountersReadTheEntrantsHistoricCharacteristics()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var reader = new AdditionalEntryCountersFamily();
        const string line = "Each historic permanent you control enters with two additional +1/+1 counters on it.";
        var reading = reader.Read(null, line);
        reading.Should().NotBeNull();
        reader.TryRender(reading!).Should().Be(line);
        var bonus = CardDefinition.Artifact("Entry bonus", "{1}")
            .WithAbility(Assert.Single(reader.Define(reading!)!.Value));
        var build = new CardBuildContext(you, null, game.Services);
        game.Place(you, DefinitionBuild.Build(bonus, build));

        var saga = CardDefinition.Enchantment("Fixture Saga", "{1}").WithSubtype(CardSubtype.Saga);
        CountersOn(await game.EnterAsync(you, DefinitionBuild.Build(saga, build))).Should().Be(2);
        CountersOn(await game.EnterAsync(you, "Sol Ring")).Should().Be(2);
        CountersOn(await game.EnterAsync(you, "Isamaru, Hound of Konda")).Should().Be(2);
        CountersOn(await game.EnterAsync(you, "Grizzly Bears")).Should().Be(0);
        CountersOn(await game.EnterAsync(game.Bob, "Sol Ring")).Should().Be(0);
    }

    [Fact]
    public void TheWarmedReplacementAllocatesNothingOnUnrelatedMoves()
    {
        using var game = new TestGame();
        var globe = game.Place(game.Alice, Globe);
        var bear = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var dragon = game.Place(game.Bob, Dragon, ZoneType.Hand);
        var replacement = game.Services.Replacements.Registered<ZoneMoveIntent>()
            .Single(effect => effect is IFaceReplacement face && face.Source == globe);
        ZoneMoveIntent[] misses =
        [
            new(bear, ZoneType.Hand, ZoneType.Battlefield, game.Alice),
            new(dragon, ZoneType.Hand, ZoneType.Battlefield, game.Bob),
            new(dragon, ZoneType.Hand, ZoneType.Graveyard),
        ];
        var matched = false;

        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 1000; i++)
            foreach (var miss in misses)
                matched |= replacement.Applies(miss, []);
        }).AtMost(0);

        matched.Should().BeFalse();
    }

    [Theory]
    [InlineData("Each Dragon you control enters with an additional +1/+1 counter on it.", false, false)]
    [InlineData("Each other Dragon creature you control enters with an additional +1/+1 counter on it.", true, true)]
    public void ThePrintedGroupRetainsCardTypeAndOtherSeparately(string line, bool creature, bool other)
    {
        var reader = new AdditionalEntryCountersFamily();
        var reading = reader.Read(null, line);
        reading.Should().NotBeNull();
        reader.TryRender(reading!).Should().Be(line);
        var frame = Assert.IsType<StaticAdditionalEntryCountersDef>(Assert.Single(reader.Define(reading!)!.Value));
        var expected = ObjectFilter.Is(CardSubtype.Dragon) & ObjectFilter.YouControl;
        if (creature) expected = (ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardSubtype.Dragon)) & ObjectFilter.YouControl;
        if (other) expected &= ObjectFilter.Other;
        frame.Recipients.Should().Be(expected);
    }

    [Theory]
    [InlineData("Each other creature you control of the chosen type enters with an additional +1/+1 counter on it.")]
    [InlineData("Each creature you control enters with an additional +1/+1 counter on it for each land that entered the battlefield under your control this turn.")]
    [InlineData("As long as an opponent lost life this turn, each other Vampire you control enters with an additional +1/+1 counter on it.")]
    [InlineData("This creature enters with an additional +1/+1 counter on it.")]
    [InlineData("Other creatures you control enter with an additional +1/+1 counters on them.")]
    public void TheReaderRefusesOtherEntryShapes(string line) =>
        new AdditionalEntryCountersFamily().Read(null, line).Should().BeNull();

    [Theory]
    [InlineData("", true)]
    [InlineData("2+ | Flying\n", false)]
    [InlineData("Choose one —\n• ", false)]
    [InlineData("Solved — ", false)]
    public void ACardBackedReadingRequiresAnUnconditionalParagraph(string before, bool allowed)
    {
        const string line = "Each Dragon you control enters with an additional +1/+1 counter on it.";
        var card = new CardEntity
        {
            Name = "Fixture Entry Bonus",
            TypeLine = "Artifact — Spacecraft",
            OracleText = before + line,
        };

        var reading = new AdditionalEntryCountersFamily().Read(card, line);

        (reading is not null).Should().Be(allowed);
    }

    private static int CountersOn(ICard card) => ((Permanent)card).Counters.Count(CounterType.PlusOnePlusOne);

    private static async Task<ICard> Cast(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        (await game.CastAsync(player, card, targets)).Should().BeTrue();
        await game.ResolveAsync();
        return card;
    }
}
