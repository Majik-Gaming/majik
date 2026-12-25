using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Discard two cards unless you discard a [kind] card" in real games (CR 608.2d, 701.9a): the cards of the pool
/// that print it, what is asked, of whom, and what leaves the hand.</summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("which card of a kind stands in for two, and what is asked of whom")]
public sealed class DiscardUnlessInAGameTests
{
    private const string Thirst = "Thirst for Knowledge";
    private const string Research = "Compulsive Research";
    private const string Wrench = "Wrench Mind";
    private const string Practical = "Practical Research";
    private const string Artifact = "Mind Stone";

    private static readonly string[] Deck = ["Mountain", "Island", "Swamp", "Forest", "Plains", "Mountain", "Island"];

    private static TestGame Table(int seats = 2, params string[] library)
    {
        var deck = library.Length == 0 ? Deck : library;
        var game = new TestGame(alice: new(Deck: deck), bob: new(Deck: deck),
            carol: seats > 2 ? new(Deck: deck) : null, dave: seats > 3 ? new(Deck: deck) : null);
        game.SetTurn(game.Alice);
        return game;
    }

    private static void Hold(TestGame game, Player player, params string[] names)
    {
        foreach (var name in names) game.Place(player, name, ZoneType.Hand);
    }

    private static string[] In(Player player, ZoneType zone) =>
        [.. player.Zones.GetZone(zone).GetCards().Select(c => c.Name)];

    // Each pick answers one question of the player, in order; null declines. What each question offered is kept.
    private static List<string[]> Answer(TestGame game, Player player, params string?[] picks)
    {
        var seen = new List<string[]>();
        foreach (var pick in picks)
            game.Script(player).QueueFromHand(options =>
            {
                seen.Add([.. options.Select(c => c.Name)]);
                return pick is null ? null : options.First(c => c.Name == pick);
            });
        return seen;
    }

    private static async Task Play(TestGame game, string name, params object[] targets)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, name == Wrench ? "BB" : name == Practical ? "3UR" : "2U");
        (await game.CastAsync(game.Alice, spell, targets)).Should().BeTrue($"{name}: {Majik.Core.CardData.CardImplementation.RefusalOf(spell)?.Reason}");
        await game.ResolveAsync();
    }

    // Tests 23, 40: the three ways out of a hand of an artifact and four others, all of them together.
    [Theory]
    [InlineData(new[] { Artifact }, new[] { Artifact })]
    [InlineData(new string?[] { null, "Grizzly Bears", "Mountain" }, new[] { "Grizzly Bears", "Mountain" })]
    [InlineData(new string?[] { null, Artifact, "Mountain" }, new[] { Artifact, "Mountain" })]
    public async Task ThirstForKnowledge_EitherOneArtifactOrTwoCards(string?[] picks, string[] discarded)
    {
        using var game = Table();
        Hold(game, game.Alice, Artifact, "Grizzly Bears");
        var asked = Answer(game, game.Alice, picks);
        var events = game.Record<DiscardedEvent>();

        await Play(game, Thirst);

        asked.Should().HaveCount(picks.Length);
        asked[0].Should().Equal([Artifact], "only an artifact is offered in place of two cards");
        events.Select(e => e.Card.Name).Should().BeEquivalentTo(discarded);
        events.Select(e => e.Together).Distinct().Should().HaveCount(1, "the cards leave together");
        In(game.Alice, ZoneType.Graveyard).Should().BeEquivalentTo([.. discarded, Thirst]);
    }

    // Tests 22, 41: no card of the kind, so there is no first question and the hand is shown to nobody.
    [Fact]
    public async Task ThirstForKnowledge_WithNoArtifact_AsksForTwoCards_AndShowsNobodyTheHand()
    {
        using var game = Table();
        Hold(game, game.Alice, "Grizzly Bears");
        var asked = Answer(game, game.Alice, "Mountain", "Island");
        var revealed = game.Record<CardRevealedEvent>();

        await Play(game, Thirst);

        asked.Should().HaveCount(2);
        asked[0].Should().HaveCount(4);
        In(game.Alice, ZoneType.Graveyard).Should().BeEquivalentTo(["Mountain", "Island", Thirst]);
        revealed.Should().BeEmpty();
    }

    // Tests 24, 42: one card, or none, goes without a question.
    [Theory]
    [InlineData(Artifact)]
    [InlineData("Grizzly Bears")]
    [InlineData(null)]
    public async Task WrenchMind_OneCardOrNone_IsNotAsked(string? card)
    {
        using var game = Table();
        if (card is not null) Hold(game, game.Bob, card);
        var asked = Answer(game, game.Bob, card);

        await Play(game, Wrench, game.Bob);

        asked.Should().BeEmpty();
        In(game.Bob, ZoneType.Hand).Should().BeEmpty();
        In(game.Bob, ZoneType.Graveyard).Should().Equal(card is null ? [] : [card]);
    }

    // Test 43 (CR 121.3, 704.5b): two cards for three draws; both are drawn, the discard happens, then the player loses.
    [Fact]
    public async Task ThirstForKnowledge_WithTwoCardsInTheLibrary_DiscardsAndThenLoses()
    {
        using var game = Table(3, "Mountain", "Island");
        var events = game.Record<DiscardedEvent>();

        await Play(game, Thirst);

        events.Should().HaveCount(2);
        game.Alice.HasLost.Should().BeTrue();
    }

    // Test 44 (CR 603.2c): one trigger for "one or more cards", one for each for "a card".
    [Fact]
    public async Task TwoCardsDiscardedTogether_TriggerOneOrMoreOnce_AndACardTwice()
    {
        using var game = Table();
        var mako = (Permanent)game.Place(game.Alice, "Marauding Mako");
        var buccaneer = (Permanent)game.Place(game.Alice, "Glint-Horn Buccaneer");
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();

        await Play(game, Thirst);

        triggers.Count(t => ReferenceEquals((t.Ability as TriggeredAbility)?.Source, mako)).Should().Be(1);
        triggers.Count(t => ReferenceEquals((t.Ability as TriggeredAbility)?.Source, buccaneer)).Should().Be(2);
        game.Bob.LifeTotal.Should().Be(18);
    }

    // Test 45: on an opponent, on yourself, on a third seat.
    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 0)]
    [InlineData(3, 2)]
    public async Task CompulsiveResearch_TheChosenPlayerDrawsAndDiscards(int seats, int chosen)
    {
        using var game = Table(seats);
        var target = game.Players[chosen];
        var asked = game.Players.Select(p => Answer(game, p, "Mountain")).ToList();

        await Play(game, Research, target);

        asked[chosen].Should().ContainSingle("that player is offered the land in place of two cards");
        asked.Where((_, i) => i != chosen).Should().OnlyContain(a => a.Count == 0);
        In(target, ZoneType.Hand).Should().BeEquivalentTo(["Island", "Swamp"]);
        In(target, ZoneType.Graveyard).Should().Contain("Mountain");
        game.Players.Where(p => p != target).Should().OnlyContain(p => p.Zones.Hand.Count == 0);
    }

    // Test 45 (CR 608.2b, 800.4a, 702.11): the target gone or untargetable in response, nothing happens.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompulsiveResearch_WithNoLegalTargetAsItResolves_DoesNothing(bool concedes)
    {
        using var game = Table(3);
        await ScenarioKit.Cast(game, game.Alice, Research, "2U", game.Bob);
        var drawn = game.Record<CardDrawnEvent>();
        if (concedes) _ = game.Game.ConcedeWhenNextChecked(game.Bob);
        else game.Place(game.Bob, "Leyline of Sanctity");

        await game.ResolveAsync();

        drawn.Should().BeEmpty();
        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Players.Should().OnlyContain(p => p.Zones.Hand.Count == 0);
    }

    // Test 46 (CR 707.10c): a copy with a new target does both steps for the new player.
    [Fact]
    public async Task CompulsiveResearch_CopiedWithANewTarget_TheNewPlayerDrawsAndDiscards()
    {
        using var game = Table(3);
        var events = game.Record<DiscardedEvent>();
        await ScenarioKit.Cast(game, game.Alice, Research, "2U", game.Bob);
        var copier = game.Place(game.Alice, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueTargets([game.Services.Stack.GetAll().Single()]);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        (await game.CastAsync(game.Alice, copier)).Should().BeTrue();

        await game.ResolveAsync();

        game.Bob.Zones.Hand.Count.Should().Be(2);
        game.Carol.Zones.Hand.Count.Should().Be(2);
        events.Select(e => e.Player).Should().Equal(game.Carol, game.Bob);
    }

    // CR 205.4a: only a basic land stands in for two.
    [Theory]
    [InlineData("Island", true)]
    [InlineData("Stomping Ground", false)]
    public async Task ThirstForDiscovery_OnlyABasicLandStandsInForTwo(string land, bool offered)
    {
        using var game = Table(2, "Grizzly Bears", "Hill Giant", "Craw Wurm", "Gray Ogre");
        Hold(game, game.Alice, land);
        var events = game.Record<DiscardedEvent>();
        var asked = offered ? Answer(game, game.Alice, land) : Answer(game, game.Alice, "Grizzly Bears", "Hill Giant");

        await Play(game, "Thirst for Discovery");

        events.Should().HaveCount(offered ? 1 : 2);
        asked.Should().HaveCount(offered ? 1 : 2);
    }

    // Test 47 (CR 702.35a, 205.1, 709.4): a card madness takes is discarded; a card of two kinds satisfies either; a split
    // card is judged with both halves.
    [Theory]
    [InlineData(Practical, "Alms of the Vein")]
    [InlineData(Practical, "Commit // Memory")]
    [InlineData(Thirst, "Seat of the Synod")]
    [InlineData(Research, "Seat of the Synod")]
    public async Task ACardThatIsOfTheKind_StandsInForTwo(string spell, string card)
    {
        using var game = Table(2, "Grizzly Bears", "Hill Giant", "Shock Troops", "Craw Wurm", "Gray Ogre");
        Hold(game, game.Alice, card);
        var asked = Answer(game, game.Alice, card);
        var events = game.Record<DiscardedEvent>();

        await Play(game, spell, spell == Research ? [game.Alice] : []);

        asked.Should().ContainSingle().Which.Should().Equal(card);
        events.Should().ContainSingle().Which.Card.Name.Should().Be(card);
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().NotContain(card);
    }

    // CR 712.8a, 715.4: in hand a card is only what its front face, or its own part and not its Adventure, says.
    [Theory]
    [InlineData(Practical, "Bonecrusher Giant // Stomp")]
    [InlineData(Research, "Bala Ged Recovery // Bala Ged Sanctuary")]
    public async Task TheOtherFaceOfACard_DoesNotStandInForTwo(string spell, string card)
    {
        using var game = Table(4, "Grizzly Bears", "Hill Giant", "Shock Troops", "Craw Wurm", "Gray Ogre");
        Hold(game, game.Alice, card);
        var asked = Answer(game, game.Alice, "Grizzly Bears", "Hill Giant");
        var events = game.Record<DiscardedEvent>();

        await Play(game, spell, spell == Research ? [game.Alice] : []);

        asked[0].Length.Should().BeGreaterThan(1, "the first question is already for one of two cards");
        events.Select(e => e.Card.Name).Should().Equal("Grizzly Bears", "Hill Giant");
    }

    // Brief: a bot takes the way out rather than losing two cards, and aims the spells well.
    [Fact]
    public async Task ABot_DiscardsTheOneCardOfTheKind()
    {
        using var game = Table();
        Hold(game, game.Bob, "Grizzly Bears", Artifact, "Hill Giant");
        game.SetAgent(game.Bob, BotSeat.Create(game.Bob, BotSeat.ConfigFor("Default", seed: 3, "heuristic")));

        await Play(game, Wrench, game.Bob);

        In(game.Bob, ZoneType.Graveyard).Should().Equal(Artifact);
        In(game.Bob, ZoneType.Hand).Should().BeEquivalentTo(["Grizzly Bears", "Hill Giant"]);
    }

    [Theory]
    [InlineData(Wrench, 1)]
    [InlineData(Research, 0)]
    public async Task ABot_AimsTheDiscardAtAnOpponent_AndTheDrawAtItself(string spell, int chosen)
    {
        using var game = Table();
        Hold(game, game.Alice, "Grizzly Bears");
        Hold(game, game.Bob, "Grizzly Bears", "Hill Giant");
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        game.AddMana(game.Alice, spell == Wrench ? "BB" : "2U");
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, BotSeat.ConfigFor("Default", seed: 3, "heuristic")));

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();

        ((Majik.Core.Spells.Spell)game.Services.Stack.GetAll().Single()).ChosenTargets.Should().Equal(game.Players[chosen]);
    }
}
