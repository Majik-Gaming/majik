using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The triggered look is private and optional, and moving a card to hand is not a draw (CR 121.1, 701.20).</summary>
[Trait("Category", "Guard")]
public sealed partial class LookAndTakeTriggerInAGameTests
{
    private const string Owl = "Arcanist's Owl";
    private const string ArtifactLook = "look at the top six cards of your library. "
        + "You may reveal an artifact card from among them and put it into your hand. "
        + "Put the rest on the bottom of your library in a random order";

    [Fact]
    public async Task AnOwlsEntryTakesAnEnchantmentFromTheTopFour()
    {
        using var game = new TestGame();
        var library = PlaceLibrary(game, "Forest", "Wastes", "Pacifism", "Hill Giant", "Sol Ring");
        game.Script(game.Alice).QueueLibraryPick(options => Assert.Single(options));
        var owl = (Permanent)game.Place(game.Alice, Owl, ZoneType.Hand);

        Enter(game, owl);
        await game.ResolveAsync();

        Assert.Equal([library[2]], game.Alice.Zones.Hand.GetCards());
        Assert.Equal(library[4], game.Alice.Zones.Library.CardsView.First());
    }


    [Theory]
    [InlineData(2, "take", 8)]
    [InlineData(4, "take", 8)]
    [InlineData(2, "decline", 8)]
    [InlineData(4, "decline", 8)]
    [InlineData(2, "no match", 8)]
    [InlineData(4, "no match", 8)]
    [InlineData(2, "take", 4)]
    [InlineData(4, "take", 4)]
    [InlineData(2, "empty", 0)]
    [InlineData(4, "empty", 0)]
    public async Task TheAbilityLooksEvenWhenTakingNothing(int seats, string answer, int size)
    {
        using var game = seats == 2 ? new TestGame(seed: 342) : new TestGame(seed: 342, carol: new(), dave: new());
        string[] names = ["Forest", "Memnite", "Wastes", "Island", "Sol Ring", "Mountain", "Plains", "Ornithopter"];
        if (answer == "no match")
        {
            names[1] = "Grizzly Bears";
            names[4] = "Hill Giant";
        }
        var library = PlaceLibrary(game, names.Take(size).ToArray());
        var source = Fixture(game, game.Alice, "When this creature enters", ArtifactLook, ZoneType.Hand);
        var witness = Fixture(game, game.Bob, "Whenever a player draws a card", "you gain 1 life", ZoneType.Battlefield);
        var life = game.Bob.LifeTotal;
        var reveals = game.Record<CardRevealedEvent>();
        var script = game.Script(game.Alice);
        var picked = answer == "take" ? library[1] : null;
        ICard[] eligible = answer is "empty" or "no match" ? [] : size == 4 ? [library[1]] : [library[1], library[4]];
        script.QueueLibraryPick(candidates =>
        {
            Assert.Equal(eligible, candidates);
            Assert.All(library.Take(6), card => Assert.True(HiddenZoneReveals.GrantsSight(card, game.Alice)));
            Assert.All(library.Skip(6), card => Assert.False(HiddenZoneReveals.GrantsSight(card, game.Alice)));
            foreach (var opponent in game.Players.Skip(1))
                Assert.All(library, card => Assert.False(HiddenZoneReveals.GrantsSight(card, opponent)));
            return picked;
        });

        Enter(game, source);
        await game.ResolveAsync();

        Assert.Equal(size == 0 ? 0 : 1, script.LibraryPicksSeen.Count);
        Assert.Equal(picked is null ? [] : [picked], game.Alice.Zones.Hand.GetCards());
        if (picked is null) Assert.Empty(reveals);
        else
        {
            var reveal = Assert.Single(reveals);
            Assert.Same(picked, reveal.Card);
            Assert.Null(reveal.Viewers);
        }
        Assert.Equal(life, witness.Controller!.LifeTotal);
        var untouched = library.Skip(6).ToArray();
        var bottom = library.Take(6).Where(card => card != picked).ToArray();
        var after = game.Alice.Zones.Library.CardsView;
        Assert.Equal(untouched, after.Take(untouched.Length));
        Assert.Equal(bottom.Select(card => card.InstanceId).Order(),
            after.Skip(untouched.Length).Select(card => card.InstanceId).Order());
        if (bottom.Length >= 4) Assert.False(bottom.SequenceEqual(after.Skip(untouched.Length)));
        Assert.All(game.Players, seat => Assert.False(seat.HasLost));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWaitingTriggerKeepsItsControllerWhenItsSourceChanges(bool leaves)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var library = PlaceLibrary(game, "Forest", "Sol Ring", "Wastes");
        var other = game.Place(game.Bob, "Memnite", ZoneType.Library);
        var source = Fixture(game, game.Alice, "When this creature enters", ArtifactLook, ZoneType.Hand);
        Enter(game, source);

        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        if (leaves) ScenarioKit.Leave(game, source);
        else game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        await game.ResolveAsync();

        Assert.Equal([library[1]], game.Alice.Zones.Hand.GetCards());
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
        Assert.Equal([other], game.Bob.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData("an artifact", "Memnite")]
    [InlineData("a Forest", "Dryad Arbor")]
    [InlineData("a sorcery", "Heaven // Earth")]
    public async Task TheChoiceUsesTheCardsTypesInTheLibrary(string kind, string match)
    {
        using var game = new TestGame();
        var library = PlaceLibrary(game, "Wastes", match);
        var source = Fixture(game, game.Alice, "When this creature enters",
            ArtifactLook.Replace("an artifact", kind, StringComparison.Ordinal), ZoneType.Hand);
        game.Script(game.Alice).QueueLibraryPick(cards => Assert.Single(cards));

        Enter(game, source);
        await game.ResolveAsync();

        Assert.Equal([library[1]], game.Alice.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task TheBotTakesAnEligibleArtifact()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var library = PlaceLibrary(game, "Darksteel Colossus", "Forest", "Sol Ring", "Grizzly Bears", "Wastes");
        var source = Fixture(game, game.Alice, "When this creature enters", ArtifactLook, ZoneType.Hand);
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice,
            new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1, PrioritySearchEnabled: false)));

        Enter(game, source);
        await game.ResolveAsync();

        Assert.Equal([library[2]], game.Alice.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task AWaitingLookResolvesInAForkWithItsOwnRandomOrder()
    {
        using var game = new TestGame(seed: 342, carol: new(), dave: new());
        var library = PlaceLibrary(game, "Forest", "Memnite", "Wastes", "Island", "Sol Ring", "Mountain", "Plains");
        var source = Fixture(game, game.Alice, "When this creature enters", ArtifactLook, ZoneType.Hand);
        Enter(game, source);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var fork = SandboxGame.From(game.Players, new GameRandom(342), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.Empty(fork.State.StackCopyIssues);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        var forkSeat = fork.State.PlayerFor(game.Alice);
        Assert.Equal(library[1].InstanceId, Assert.Single(forkSeat.Zones.Hand.GetCards()).InstanceId);
        await game.ResolveAsync();
        Assert.Equal(forkSeat.Zones.Library.CardsView.Select(card => card.InstanceId),
            game.Alice.Zones.Library.CardsView.Select(card => card.InstanceId));
    }

    [Theory]
    [InlineData("an artifact, creature, or land", "it", "a random order")]
    [InlineData("an artifact or creature or land", "it", "a random order")]
    [InlineData("a permanent", "it", "a random order")]
    [InlineData("a historic", "it", "a random order")]
    [InlineData("a blue", "it", "a random order")]
    [InlineData("a noncreature, nonland", "it", "a random order")]
    [InlineData("an artifact", "that card", "a random order")]
    [InlineData("an artifact", "it", "any order")]
    public void WordingOutsideTheProvedShapeIsRefused(string kind, string reference, string order)
    {
        var words = ArtifactLook.Replace("an artifact", kind, StringComparison.Ordinal)
            .Replace("put it into", $"put {reference} into", StringComparison.Ordinal)
            .Replace("a random order", order, StringComparison.Ordinal);
        Assert.Null(TriggerProductGame.TryFrame("When this creature enters", words));
    }

    private static Permanent Fixture(TestGame game, Player owner, string trigger, string effect, ZoneType zone)
    {
        var definition = CardDefinition.Creature("Fixture Looker", "", 2, 4)
            .WithAbility(TriggerProductGame.Frame(trigger, effect)).Build();
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition, owner), zone);
    }

    private static ICard[] PlaceLibrary(TestGame game, params string[] cards) =>
        [.. cards.Select(name => game.Place(game.Alice, name, ZoneType.Library))];

    private static void Enter(TestGame game, Permanent source)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
    }
}
