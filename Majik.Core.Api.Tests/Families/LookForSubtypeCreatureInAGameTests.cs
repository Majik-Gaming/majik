using Majik.Bot;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LookForSubtypeCreatureInAGameTests
{
    private const string Instruction = "Look at the top five cards of your library. You may put a Klingon or Warrior "
        + "creature card from among them onto the battlefield. Put the rest on the bottom of your library in a random order";
    private const int Seed = 350981247;
    private static EffectDef.LookForSubtypeCreatureToBattlefield Effect() =>
        Assert.IsType<EffectDef.LookForSubtypeCreatureToBattlefield>(LookForSubtypeCreaturePhrase.Read(Instruction));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PrivatelyOffersEachCreatureWithEitherSubtypeOnce(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(seed: Seed, carol: extra, dave: extra);
        var cards = Library(game, "Warship Flight Crew", "Ambassador Oak", "Defense Force Aggressor",
            "Universal Automaton", "Nameless Inversion", "Forest");
        var script = game.Script(game.Alice);
        var reveals = game.Record<CardRevealedEvent>();
        var casts = game.Record<SpellCastEvent>();
        script.QueueLibraryPick(options =>
        {
            Assert.Equal(cards.Take(4), options);
            Assert.All(cards.Take(5), card => Assert.True(SeatCardView.Of(game.Alice, card).MayKnowFace));
            Assert.All(game.Players.Skip(1), other =>
                Assert.All(cards, card => Assert.False(SeatCardView.Of(other, card).MayKnowFace)));
            return cards[1];
        });

        await Activate(game, Effect());
        GameRandomRegistry.Set(game.Alice, new GameRandom(Seed));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, cards[1].Zone);
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView,
            card => card is Permanent { IsToken: true } && CurrentCharacteristics.HasSubtype(card, CardSubtype.Warrior));
        Assert.False(((Permanent)cards[1]).IsAttacking());
        Assert.Empty(reveals);
        Assert.Empty(casts);
        Assert.Equal(cards.Skip(5).Concat(Randomized([cards[0], cards[2], cards[3], cards[4]])),
            game.Alice.Zones.Library.CardsView);
        Assert.Equal("Put a Klingon or Warrior creature card onto the battlefield", Assert.Single(script.LibraryPicksSeen).KindLabel);
    }

    // CR 712.6a: in a library a double-faced card has only its front face's types.
    [Fact]
    public async Task OnlyTheFrontFaceOfADoubleFacedCardCounts()
    {
        using var game = new TestGame(seed: Seed);
        var cards = Library(game, "Grub, Storied Matriarch", "Invasion of Lorwyn", "Tales of Master Seshiro", "Akoum Warrior", "Forest");
        game.Script(game.Alice).QueueLibraryPick(options => Assert.Single(options));

        await Activate(game, Effect());
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, cards[3].Zone);
        Assert.All(cards.Where(card => card != cards[3]), card => Assert.Equal(ZoneType.Library, card.Zone));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task EmptyShortAndEligibleLibrariesAllowTakingNothing(int size)
    {
        using var game = new TestGame();
        string[] names = ["Forest", "Nameless Inversion", "Goblin Piker"];
        var cards = Library(game, names[..size]);
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(options =>
        {
            Assert.Equal(cards.Skip(2), options);
            return null;
        });
        await Activate(game, Effect());
        GameRandomRegistry.Set(game.Alice, new GameRandom(Seed));
        await game.ResolveAsync();

        Assert.Equal(size == 0 ? 0 : 1, script.LibraryPicksSeen.Count);
        Assert.Equal(Randomized(cards), game.Alice.Zones.Library.CardsView);
        Assert.Single(game.Alice.Zones.Battlefield.CardsView);
        Assert.False(game.Alice.HasLost);
    }

    [Fact]
    public async Task ALongLookChecksEachCardAndLeavesTheUnseenTailAlone()
    {
        using var game = new TestGame();
        var cards = Library(game, [.. Enumerable.Repeat("Goblin Piker", 100), "Plains", "Wastes"]);
        game.Script(game.Alice).QueueLibraryPick(options =>
        {
            Assert.Equal(cards.Take(100), options);
            return options[^1];
        });
        await Activate(game, new EffectDef.LookForSubtypeCreatureToBattlefield(100, Effect().Subtypes));
        GameRandomRegistry.Set(game.Alice, new GameRandom(Seed));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, cards[99].Zone);
        Assert.Equal(cards.Skip(100).Concat(Randomized(cards.Take(99))), game.Alice.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData("Grafdigger's Cage", false, ZoneType.Library)]
    [InlineData("Grafdigger's Cage", true, ZoneType.Library)]
    [InlineData("Containment Priest", false, ZoneType.Exile)]
    public async Task BottomsAForbiddenEntryAndLeavesARedirectedCardInExile(string obstacle, bool arrivesDuringLook, ZoneType destination)
    {
        using var game = new TestGame();
        var cards = Library(game, "Island", "Goblin Piker", "Forest", "Nameless Inversion", "Plains", "Wastes");
        if (!arrivesDuringLook) game.Enter(game.Bob, obstacle);
        game.Script(game.Alice).QueueLibraryPick(options =>
        {
            if (!arrivesDuringLook && destination == ZoneType.Library)
            {
                Assert.Empty(options);
                return null;
            }

            Assert.Same(cards[1], Assert.Single(options));
            if (arrivesDuringLook) game.Enter(game.Bob, obstacle);
            return cards[1];
        });
        await Activate(game, Effect());
        GameRandomRegistry.Set(game.Alice, new GameRandom(Seed));
        await game.ResolveAsync();

        Assert.Equal(destination, cards[1].Zone);
        var rest = cards.Take(5).Where(card => card.Zone == ZoneType.Library);
        Assert.Equal(cards.Skip(5).Concat(Randomized(rest)), game.Alice.Zones.Library.CardsView);
    }

    [Fact]
    public async Task AShuffleDuringTheChoiceEndsTheLookAtThoseObjects()
    {
        using var game = new TestGame();
        var cards = Library(game, "Goblin Piker", "Forest", "Island", "Mountain", "Plains", "Wastes");
        Card[] shuffled = [];
        game.Script(game.Alice).QueueLibraryPick(options =>
        {
            game.Alice.Zones.Library.Shuffle(new GameRandom(Seed));
            shuffled = [.. game.Alice.Zones.Library.CardsView.Cast<Card>()];
            return Assert.Single(options);
        });
        await Activate(game, Effect());
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Library, cards[0].Zone);
        Assert.Equal(shuffled, game.Alice.Zones.Library.CardsView);
    }

    [Fact]
    public async Task TheChosenCreatureMakesItsChoiceAsItEnters()
    {
        using var game = new TestGame();
        var template = game.Place(game.Bob, "Ambassador Oak");
        var cards = Library(game, "Clone");
        var script = game.Script(game.Alice);
        script.QueueLibraryPick(options => Assert.Single(options));
        script.QueueFromPile(template);
        var effect = new EffectDef.LookForSubtypeCreatureToBattlefield(5, Seq.Of(CardSubtype.Shapeshifter, CardSubtype.Warrior));

        await Activate(game, effect);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, cards[0].Zone);
        Assert.Equal("Ambassador Oak", game.Services.Effects.Compute((Permanent)cards[0]).Name);
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView,
            card => card is Permanent { IsToken: true } && CurrentCharacteristics.HasSubtype(card, CardSubtype.Warrior));
    }

    [Theory]
    [InlineData("client", false)]
    [InlineData("client", true)]
    [InlineData("search", false)]
    [InlineData("search", true)]
    [InlineData("engine", false)]
    [InlineData("engine", true)]
    public async Task BothBotsTakeTheBestFreeCreatureAndDeclineHarmfulEntry(string bot, bool harmful)
    {
        using var game = new TestGame();
        var cards = harmful ? Library(game, "Flametongue Kavu", "Forest")
            : Library(game, "Universal Automaton", "Hearthcage Giant", "Mountain");
        var effect = harmful ? new EffectDef.LookForSubtypeCreatureToBattlefield(5, Seq.Of(CardSubtype.Kavu, CardSubtype.Klingon))
            : Effect();
        await Activate(game, effect);
        if (bot == "search")
        {
            var agent = new SearchAgent(game.Alice);
            game.SetAgent(game.Alice, agent);
            var next = agent.NextDecisionAsync();
            var resolving = game.ResolveAsync();
            while (await Task.WhenAny(resolving, next).WaitAsync(HangGuard.Bound) == next)
            {
                var pass = (await next).LegalMoves.Single(move => move.IsPass);
                next = agent.NextDecisionAsync();
                agent.SupplyMove(pass);
            }
            await resolving;
        }
        else
        {
            game.SetAgent(game.Alice, bot == "engine" ? new HeuristicBotAgent()
                : new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false)));
            await game.ResolveAsync();
        }

        Assert.Equal(harmful ? ZoneType.Library : ZoneType.Battlefield, cards[1].Zone);
        Assert.Equal(ZoneType.Library, cards[0].Zone);
    }

    [Fact]
    public async Task ForksCanAnswerDifferentlyAfterTheSourceChangesControllerAndLeaves()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var cards = Library(game, "Universal Automaton", "Goblin Piker", "Forest", "Island", "Nameless Inversion", "Wastes");
        var source = TriggerSource(game, game.Alice);
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        source.ChangeController(game.Bob);
        game.Leave(source, ZoneType.Exile);
        GameRandomRegistry.Set(game.Alice, new GameRandom(Seed));

        foreach (var pick in new[] { 0, 1 })
        {
            var fork = SandboxGame.From(game.Players, new GameRandom(Seed), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueLibraryPick(options => options[pick]);
                return script;
            }, game.Services.Stack, game.Services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared);
            Assert.Empty(fork.State.StackCopyIssues);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            Assert.Equal(ZoneType.Battlefield, fork.State.CardMap[cards[pick].InstanceId].Zone);
            Assert.Equal(ZoneType.Library, fork.State.CardMap[cards[1 - pick].InstanceId].Zone);
        }
        Assert.Equal(cards, game.Alice.Zones.Library.CardsView);
        Assert.NotNull(game.Services.Stack.Top);
        game.Script(game.Alice).QueueLibraryPick(_ => null);
        await game.ResolveAsync();
        Assert.Equal(cards.Skip(5).Concat(Randomized(cards.Take(5))), game.Alice.Zones.Library.CardsView);
    }

    [Fact]
    public async Task ACopyOfTheSourceMakesItsOwnControllerLook()
    {
        using var game = new TestGame();
        var original = TriggerSource(game, game.Bob);
        await game.ResolveAsync();
        var cards = Library(game, "Goblin Piker", "Forest");
        var theirs = game.Place(game.Bob, "Universal Automaton", ZoneType.Library);
        using (game.Game.EnterScope())
            Assert.Single(TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones));

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, cards[0].Zone);
        Assert.Equal(ZoneType.Library, theirs.Zone);
        Assert.Single(game.Script(game.Alice).LibraryPicksSeen);
        Assert.Empty(game.Script(game.Bob).LibraryPicksSeen);
    }

    private static Permanent TriggerSource(TestGame game, Player owner)
    {
        var definition = CardDefinition.Creature("Fixture Looker", "", 2, 4)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), Effect())).Build();
        var source = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition, owner), ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, owner);
        return source;
    }

    private static Card[] Library(TestGame game, params string[] names) =>
        [.. names.Select(name => game.Place(game.Alice, name, ZoneType.Library))];

    private static List<Card> Randomized(IEnumerable<Card> cards)
    {
        var result = cards.ToList();
        if (result.Count > 1) new GameRandom(Seed).Shuffle(result);
        return result;
    }

    private static async Task<Permanent> Activate(TestGame game, EffectDef effect)
    {
        var source = (Permanent)game.Place(game.Alice, "Sol Ring");
        var ability = Install(source, effect);
        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        return source;
    }

    private static ActivatedAbility Install(Permanent source, EffectDef effect)
    {
        var ability = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{R}")), default,
            effect, TimingDef.AnyTime).Bind(source, source.Controller!, "look");
        source.AddAbility(ability);
        return ability;
    }
}
