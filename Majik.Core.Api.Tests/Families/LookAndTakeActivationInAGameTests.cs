using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Orb of Dragonkind's last line in real games: look at seven, may reveal a Dragon card and take it,
/// bottom the rest in a random order (CR 401.4, 608.2c, 701.20).</summary>
[Trait("Category", "Guard")]
[PlaysFamily(LookAndTakeActivationFamily.FamilyName)]
public sealed partial class LookAndTakeActivationInAGameTests
{
    private const string Orb = "Orb of Dragonkind";
    private const string Tracker = "Brightwood Tracker";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name is Orb or Tracker;

    private static readonly string[] Deck =
        ["Forest", "Shivan Dragon", "Memnite", "Wastes", "Ornithopter", "Plains", "Island", "Swamp", "Mountain"];

    [Fact]
    public async Task PayingAndSacrificingItLooksAtSevenAndTakesTheRevealedDragon()
    {
        using var game = new TestGame(playersGame: false);
        var (orb, library) = Arrange(game, game.Alice, Deck);
        var dragon = library[1];
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(game.Alice).QueueLibraryPick(cards => Assert.Single(cards));

        await Activate(game, game.Alice, orb);
        Assert.Equal(ZoneType.Graveyard, orb.Zone);
        await game.ResolveAsync();

        Assert.Contains(dragon, game.Alice.Zones.Hand.GetCards());
        var reveal = Assert.Single(reveals);
        Assert.Same(dragon, reveal.Card);
        Assert.Null(reveal.Viewers);
        Assert.Empty(draws);
        AssertBottomed(game.Alice, library, library.Take(7).Where(card => !ReferenceEquals(card, dragon)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DecliningOrHavingNoMatchRevealsNothingAndBottomsAllSeven(bool hasDragon)
    {
        using var game = new TestGame();
        var names = hasDragon ? Deck : Deck.Select(n => n == "Shivan Dragon" ? "Grizzly Bears" : n).ToArray();
        var (orb, library) = Arrange(game, game.Alice, names);
        var reveals = game.Record<CardRevealedEvent>();
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(cards =>
        {
            Assert.Equal(hasDragon ? 1 : 0, cards.Count);
            return null;
        });

        await Activate(game, game.Alice, orb);
        await game.ResolveAsync();

        Assert.Single(script.LibraryPicksSeen);
        Assert.Empty(reveals);
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
        AssertBottomed(game.Alice, library, library.Take(7));
    }

    [Fact]
    public async Task ADragonCardIsAnyCardWithTheSubtype()
    {
        using var game = new TestGame();
        var (orb, library) = Arrange(game, game.Alice,
            ["Crib Swap", "Dragon's Hoard", "Changeling Outcast", "Memnite", "Shivan Dragon", "Wastes", "Forest"]);
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(cards =>
        {
            Assert.Equal([library[0], library[2], library[4]], cards);
            return library[0];
        });

        await Activate(game, game.Alice, orb);
        await game.ResolveAsync();

        Assert.Contains(library[0], game.Alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(6)]
    public async Task AShortLibraryGivesWhatItHasAndNobodyLoses(int size)
    {
        using var game = new TestGame();
        var (orb, library) = Arrange(game, game.Alice, Deck.Take(size).ToArray());
        if (size > 1) game.Script(game.Alice).QueueLibraryPick(cards => cards.Single());

        await Activate(game, game.Alice, orb);
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        Assert.False(game.Alice.HasLost);
        Assert.Equal(size > 1 ? 1 : 0, game.Alice.Zones.Hand.GetCards().Count());
        Assert.Equal(size > 1 ? size - 1 : size, game.Alice.Zones.Library.CardsView.Count());
    }

    [Fact]
    public async Task ACounteredAbilityKeepsItsCostsPaid()
    {
        using var game = new TestGame();
        var (orb, library) = Arrange(game, game.Alice, Deck);
        var script = game.Script(game.Alice);
        await Activate(game, game.Alice, orb);
        var ability = game.Services.Stack.Top!;
        // CR 701.5a: what a "counter target activated ability" spell does to it.
        OracleSpellBinder.RemoveFromStack(game.Services.Stack, ability);

        await game.ResolveAsync();

        Assert.Empty(script.LibraryPicksSeen);
        Assert.Equal(ZoneType.Graveyard, orb.Zone);
        Assert.Equal(library, game.Alice.Zones.Library.CardsView);
    }

    [Fact]
    public async Task OnlyTheObjectsLookedAtThatAreStillThereAreMoved()
    {
        using var game = new TestGame();
        var (orb, library) = Arrange(game, game.Alice, Deck);
        var dragon = library[1];
        var departed = library[2];
        ICard? added = null;
        game.Script(game.Alice).QueueLibraryPick(cards =>
        {
            ZoneService.MoveNonbattlefieldCards([dragon, departed], ZoneType.Graveyard);
            added = game.Place(game.Alice, "Swamp", ZoneType.Library);
            return dragon;
        });

        await Activate(game, game.Alice, orb);
        await game.ResolveAsync();

        Assert.Empty(game.Alice.Zones.Hand.GetCards());
        Assert.Contains(dragon, game.Alice.Zones.Graveyard.GetCards());
        Assert.Contains(departed, game.Alice.Zones.Graveyard.GetCards());
        // The cards never looked at stay on top, in order; the five still there go below them.
        Assert.Equal([library[7], library[8], added!], game.Alice.Zones.Library.CardsView.Take(3));
        Assert.Equal(8, game.Alice.Zones.Library.CardsView.Count());
    }

    [Theory]
    [InlineData(7)]
    [InlineData(20)]
    [InlineData(100)]
    public async Task TheNumberLookedAtIsData(int count)
    {
        using var game = new TestGame();
        var cards = Enumerable.Range(0, 100)
            .Select(i => (ICard)game.Place(game.Alice, i % 3 == 0 ? "Shivan Dragon" : "Wastes", ZoneType.Library)).ToArray();
        var script = game.Script(game.Alice);
        var source = (Permanent)game.Place(game.Alice, "Sol Ring");
        var effect = new EffectDef.LookAndTakeToHand(count, new CostSpellFilter.Subtype(CardSubtype.Dragon));
        var ability = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{R}")), Seq<Majik.Core.Targeting.TargetSpec>.Empty,
            effect, TimingDef.AnyTime).Bind(source, game.Alice, "look");
        source.AddAbility(ability);
        script.QueueLibraryPick(eligible =>
        {
            Assert.Equal((count + 2) / 3, eligible.Count);
            return eligible[0];
        });

        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.Single(game.Alice.Zones.Hand.GetCards());
        Assert.Equal(99, game.Alice.Zones.Library.CardsView.Count());
        Assert.Equal(cards.Skip(count), game.Alice.Zones.Library.CardsView.Take(100 - count));
    }

    /// <summary>A card in a library has only its front face's characteristics (CR 712.6a): a creature with a land on
    /// its back is not a land card. The seat reads the kind with its article.</summary>
    [Theory]
    [InlineData(CardType.Land, "Forest", "Reveal a land card")]
    [InlineData(CardType.Artifact, "Memnite", "Reveal an artifact card")]
    [InlineData(CardType.Creature, "Tangled Florahedron", "Reveal a creature card")]
    public async Task TheKindReadsTheFrontFace(CardType kind, string match, string label)
    {
        using var game = new TestGame();
        string[] names = kind == CardType.Creature ? ["Wastes", "Tangled Florahedron"] : ["Tangled Florahedron", match];
        var library = names.Select(name => (ICard)game.Place(game.Alice, name, ZoneType.Library)).ToArray();
        var source = (Permanent)game.Place(game.Alice, "Sol Ring");
        var ability = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{R}")), Seq<Majik.Core.Targeting.TargetSpec>.Empty,
            new EffectDef.LookAndTakeToHand(2, new CostSpellFilter.Type(kind)), TimingDef.AnyTime).Bind(source, game.Alice, "look");
        source.AddAbility(ability);
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(cards => Assert.Single(cards));

        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        Assert.Equal([library[1]], game.Alice.Zones.Hand.GetCards());
        Assert.Equal(label, Assert.Single(script.LibraryPicksSeen).KindLabel);
    }

    /// <summary>A source that stays on the battlefield can change hands or leave before its ability resolves: the
    /// seat that activated it still looks at its own library (CR 109.5, 113.7a).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATrackerLooksForTheSeatThatActivatedIt(bool leaves)
    {
        using var game = new TestGame(carol: new());
        var library = new[] { "Wastes", "Grizzly Bears", "Forest", "Hill Giant", "Craw Wurm" }
            .Select(name => (ICard)game.Place(game.Alice, name, ZoneType.Library)).ToArray();
        var tracker = (Permanent)game.Place(game.Alice, Tracker);
        tracker.ClearSummoningSickness();
        game.Script(game.Alice).QueueLibraryPick(cards =>
        {
            Assert.Equal([library[1], library[3]], cards);
            return library[3];
        });
        game.AddMana(game.Alice, "{5}{G}");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(tracker.Abilities.OfType<ActivatedAbility>())));
        Assert.True(tracker.IsTapped);
        if (leaves) game.Leave(tracker, ZoneType.Graveyard);
        else game.Services.Effects.Register(Majik.Core.Effects.ControlEffects.Gain(tracker, game.Bob));

        await game.ResolveAsync();

        Assert.Equal([library[3]], game.Alice.Zones.Hand.GetCards());
        Assert.Equal(library[4], game.Alice.Zones.Library.CardsView.First());
        Assert.Equal(4, game.Alice.Zones.Library.CardsView.Count());
    }

    private static (Permanent Orb, ICard[] Library) Arrange(TestGame game, Player player, IReadOnlyList<string> names)
    {
        var library = names.Select(name => (ICard)game.Place(player, name, ZoneType.Library)).ToArray();
        return ((Permanent)game.Place(player, Orb), library);
    }

    private static async Task Activate(TestGame game, Player player, Permanent orb)
    {
        var ability = Assert.Single(orb.Abilities.OfType<ActivatedAbility>());
        game.AddMana(player, "{R}");
        Assert.True(await game.ActivateAsync(player, ability));
    }

    /// <summary>The cards never looked at stay on top in their order; the named ones are below them.</summary>
    private static void AssertBottomed(Player player, IReadOnlyList<ICard> library, IEnumerable<ICard> rest)
    {
        var bottomed = rest.ToArray();
        var now = player.Zones.Library.CardsView;
        var untouched = library.Skip(7).ToArray();
        Assert.Equal(untouched, now.Take(untouched.Length));
        Assert.Equal(bottomed.Select(c => c.InstanceId).Order(), now.Skip(untouched.Length).Select(c => c.InstanceId).Order());
    }
}
