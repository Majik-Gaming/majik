using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(LinkedCreatureTypeLibraryFamily.FamilyName)]
public sealed partial class LinkedCreatureTypeLibraryInAGameTests
{
    private const string Horn = "Herald's Horn";
    private static readonly LinkedCreatureTypeLibraryFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimChoosesOnEntryDiscountsItsCreatureAndRevealsTheSameCard(string name)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var you = game.Carol;
        var horn = await CastHorn(game, you, "Dragon", name);
        Assert.Equal("Dragon", CreatureTypes.ChosenFor(horn));

        var dragon = game.Place(you, "Stormbreath Dragon", ZoneType.Hand);
        AssertCost(game, you, dragon, "2RR");
        game.AddMana(you, "2RR");
        Assert.True(await game.CastAsync(you, dragon));
        Assert.Equal(4, Assert.IsType<Spell>(game.Services.Stack.Top).ManaSpent.Total);
        await game.ResolveAsync();

        var top = PutOnTop(game, you, "Shivan Dragon");
        var seen = game.Record<CardRevealedEvent>();
        ObserveLook(game, you, top, eligible: true, take: true);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Same(top, Assert.Single(seen).Card);
        Assert.Equal(ZoneType.Hand, top.Zone);
        Assert.Equal(ZoneType.Battlefield, horn.Zone);
    }

    [Fact]
    public async Task TwoHornsChooseDifferentTypesAndOnlyCreatureSpellsGetTheirDiscounts()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var first = await CastHorn(game, you, "Dragon");
        var second = await CastHorn(game, you, "Giant");
        var dragon = game.Place(you, "Stormbreath Dragon", ZoneType.Hand);
        var giant = game.Place(you, "Hill Giant", ZoneType.Hand);
        var changeling = game.Place(you, "Chameleon Colossus", ZoneType.Hand);
        var kindred = game.Place(you, "Nameless Inversion", ZoneType.Hand);
        Assert.True(CurrentCharacteristics.HasSubtype(kindred, CardSubtype.Dragon));
        Assert.False(CurrentCharacteristics.HasType(kindred, CardType.Creature));

        AssertCost(game, you, dragon, "2RR");
        AssertCost(game, you, giant, "2R");
        AssertCost(game, you, changeling, "GG");
        AssertCost(game, you, kindred, "1B");

        game.AddMana(you, "GG");
        Assert.True(await game.CastAsync(you, changeling));
        Assert.Equal(2, Assert.IsType<Spell>(game.Services.Stack.Top).ManaSpent.Total);
        await game.ResolveAsync();
        Assert.Equal("Dragon", CreatureTypes.ChosenFor(first));
        Assert.Equal("Giant", CreatureTypes.ChosenFor(second));
    }

    [Theory]
    [InlineData("Chameleon Colossus", true, true)]
    [InlineData("Shivan Dragon", true, false)]
    [InlineData("Nameless Inversion", false, false)]
    [InlineData("Grizzly Bears", false, false)]
    public async Task ALookShowsOnlyItsTopCardAndOnlyAnAcceptedMatchingCreatureIsRevealed(
        string topName, bool eligible, bool take)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        await CastHorn(game, you, "Dragon");
        var beneath = PutOnTop(game, you, "Forest");
        var top = PutOnTop(game, you, topName);
        var before = you.Zones.Library.CardsView.ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(reveal =>
        {
            Assert.Same(top, reveal.Card);
            Assert.Equal(ZoneType.Library, top.Zone);
            Assert.All(game.Players, viewer => Assert.True(HiddenZoneReveals.GrantsSight(top, viewer)));
        });
        ObserveLook(game, you, top, eligible, take, beneath);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Single(game.Script(you).LibraryPicksSeen);
        Assert.Equal(take ? 1 : 0, reveals.Count);
        Assert.Equal(take ? ZoneType.Hand : ZoneType.Library, top.Zone);
        Assert.Equal(take ? before.Skip(1) : before, you.Zones.Library.CardsView);
        Assert.All(game.Players, viewer => Assert.False(HiddenZoneReveals.GrantsSight(top, viewer)));
    }

    [Fact]
    public async Task AnEmptyLibraryHasNoLookOrReveal()
    {
        using var game = new TestGame();
        await CastHorn(game, game.Alice, "Elf");
        var reveals = game.Record<CardRevealedEvent>();
        Assert.Empty(game.Alice.Zones.Library.CardsView);

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Empty(game.Script(game.Alice).LibraryPicksSeen);
        Assert.Empty(reveals);
        Assert.Empty(game.Alice.Zones.Hand.CardsView);
    }

    [Fact]
    public async Task LosingControlMovesTheDiscountAndTheNextUpkeepToTheNewController()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var old = game.Alice;
        var next = game.Carol;
        var horn = await CastHorn(game, old, "Dragon");
        var first = PutOnTop(game, old, "Shivan Dragon");
        var second = PutOnTop(game, next, "Shivan Dragon");
        var oldSpell = game.Place(old, "Stormbreath Dragon", ZoneType.Hand);
        var nextSpell = game.Place(next, "Stormbreath Dragon", ZoneType.Hand);
        game.Services.Effects.Register(ControlEffects.Gain(horn, next));

        AssertCost(game, old, oldSpell, "3RR");
        AssertCost(game, next, nextSpell, "2RR");
        game.SetTurn(old);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Empty(game.Script(old).LibraryPicksSeen);
        Assert.Equal(ZoneType.Library, first.Zone);

        game.SetTurn(next);
        ObserveLook(game, next, second, eligible: true, take: true);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Hand, second.Zone);
        Assert.Equal(ZoneType.Library, first.Zone);
        Assert.Equal("Dragon", CreatureTypes.ChosenFor(horn));
    }

    [Fact]
    public async Task ATriggerQueuedBeforeABlinkStillUsesTheOriginalChoice()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var horn = await CastHorn(game, you, "Dragon");
        var old = horn.Ref;
        var top = PutOnTop(game, you, "Shivan Dragon");
        game.Services.EventBus.Publish(new StepStartedEvent(StepStateType.Upkeep, you));
        await Announce(game, you);
        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Equal(old, firing.SourceObject);

        game.Leave(horn, ZoneType.Exile);
        ChooseType(game, you, "Giant");
        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardAsync(horn, ZoneType.Exile, ZoneType.Battlefield,
                new ResolutionContext(you, null, game.Context(you), []), you);
        Assert.NotEqual(old, horn.Ref);
        Assert.Equal("Giant", CreatureTypes.ChosenFor(horn));
        AssertCost(game, you, game.Place(you, "Hill Giant", ZoneType.Hand), "2R");
        AssertCost(game, you, game.Place(you, "Stormbreath Dragon", ZoneType.Hand), "3RR");
        ObserveLook(game, you, top, eligible: true, take: true);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, top.Zone);
    }

    [Fact]
    public async Task AReenteredLibraryObjectIsNotTheOneThePlayerLookedAt()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        await CastHorn(game, you, "Dragon");
        var top = PutOnTop(game, you, "Shivan Dragon");
        var old = top.Ref;
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(you).QueueLibraryPick(candidates =>
        {
            Assert.Same(top, Assert.Single(candidates));
            game.Services.Zones.MoveCard(top, ZoneType.Library, ZoneType.Exile);
            game.Services.Zones.MoveCard(top, ZoneType.Exile, ZoneType.Library);
            Assert.NotEqual(old, top.Ref);
            return top;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(ZoneType.Library, top.Zone);
        Assert.Empty(reveals);
    }

    [Fact]
    public async Task AnEnteringArtifactCopyPicksItsOwnTypeAndBothReadersKeepIt()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var original = await CastHorn(game, game.Bob, "Dragon");
        game.Script(you).QueueFromPile(original);
        ChooseType(game, you, "Giant");
        var copy = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(you, "Sculpting Steel"));
        Assert.Equal("Giant", CreatureTypes.ChosenFor(copy));
        Assert.Equal("Dragon", CreatureTypes.ChosenFor(original));

        AssertCost(game, you, game.Place(you, "Hill Giant", ZoneType.Hand), "2R");
        AssertCost(game, you, game.Place(you, "Stormbreath Dragon", ZoneType.Hand), "3RR");
        AssertCost(game, game.Bob, game.Place(game.Bob, "Stormbreath Dragon", ZoneType.Hand), "2RR");
        var top = PutOnTop(game, you, "Hill Giant");
        game.SetTurn(you);
        ObserveLook(game, you, top, eligible: true, take: true);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Hand, top.Zone);
    }

    [Fact]
    public async Task BecomingAHornWithoutEnteringDoesNotBorrowACreatureTypeChoice()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var original = await CastHorn(game, game.Bob, "Dragon");
        ChooseType(game, you, "Elf");
        var automaton = Assert.IsAssignableFrom<Permanent>(await game.EnterAsync(you, "Adaptive Automaton"));
        var elf = game.Place(you, "Elvish Archdruid", ZoneType.Hand);

        CopyEffects.RegisterCopy(game.Services.Effects, automaton, original);
        Assert.Equal(Horn, automaton.GetEffectiveName());
        Assert.Equal("Elf", CreatureTypes.ChosenFor(automaton));
        AssertCost(game, you, elf, "1GG");

        var top = PutOnTop(game, you, "Elvish Archdruid");
        game.SetTurn(you);
        ObserveLook(game, you, top, eligible: false, take: false);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Library, top.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StrictCommanderCastsTheGeneratedHornAndUsesBothLinkedEffects(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Horn], EmbeddedCardRepository.Shared, seats));
        var deck = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Atarka, World Render"]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        await CastHorn(game, you, "Dragon");
        var dragon = game.Place(you, "Stormbreath Dragon", ZoneType.Hand);
        AssertCost(game, you, dragon, "2RR");
        game.AddMana(you, "2RR");
        Assert.True(await game.CastAsync(you, dragon));
        await game.ResolveAsync();

        var top = PutOnTop(game, you, "Shivan Dragon");
        ObserveLook(game, you, top, eligible: true, take: true);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Hand, top.Zone);
    }

    private static void ChooseType(TestGame game, Player chooser, string type) =>
        game.Script(chooser).QueueChoice(choices => [Assert.Single(choices.OfType<CreatureTypeOption>(), option => option.Name == type)]);

    private static async Task<Permanent> CastHorn(TestGame game, Player you, string type, string name = Horn)
    {
        game.SetTurn(you);
        ChooseType(game, you, type);
        var horn = await ScenarioKit.Cast(game, you, name, "3");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, horn.Zone);
        return Assert.IsAssignableFrom<Permanent>(horn);
    }

    private static void AssertCost(TestGame game, Player caster, ICard cast, string cost) =>
        Assert.Equal(ManaCost.Parse(cost), CostReduction.GetEffectiveCost(cast, caster, game.Players));

    private static Card PutOnTop(TestGame game, Player player, string name)
    {
        var card = game.Place(player, name, ZoneType.Library);
        var library = player.Zones.Library;
        library.RemoveCard(card);
        library.InsertCardAt(0, card);
        return card;
    }

    private static void ObserveLook(TestGame game, Player you, ICard top, bool eligible, bool take, ICard? beneath = null) =>
        game.Script(you).QueueLibraryPick(candidates =>
        {
            Assert.Equal(eligible ? new[] { top } : [], candidates);
            Assert.True(HiddenZoneReveals.GrantsSight(top, you));
            if (beneath is not null) Assert.False(HiddenZoneReveals.GrantsSight(beneath, you));
            Assert.All(game.Players.Where(player => player != you),
                viewer => Assert.False(HiddenZoneReveals.GrantsSight(top, viewer)));
            return take ? top : null;
        });

    private static async Task Announce(TestGame game, Player active)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(active,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(active));
    }
}
