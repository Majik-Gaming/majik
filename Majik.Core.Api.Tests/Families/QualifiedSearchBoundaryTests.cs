using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("private searches across save and replay, player departures, and controller changes")]
public sealed partial class QualifiedSearchBoundaryTests
{
    private const string Kirk = "Captain Kirk, Boldly Going";
    private const string Enterprise = "Starship Enterprise";

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheStolenAndCopiedSearchesUseTheirControllersAfterTheSourceLeaves(int seats)
    {
        var stock = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats >= 3 ? stock : null;
        using var game = new TestGame(stock, stock, extra, dave: seats == 4 ? stock : null, playersGame: true);
        var you = game.Alice;
        var copier = game.Players[^1];
        var kirk = game.Place(game.Bob, Kirk, ZoneType.Hand);
        var originalFind = game.Place(you, Enterprise, ZoneType.Graveyard);
        var copiedFind = game.Place(copier, "Plains", ZoneType.Graveyard);
        game.Script(you).QueueMode(2);
        game.Script(copier).QueueMode(2);
        var revealed = game.Record<CardRevealedEvent>();

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(kirk, ZoneType.Hand, ZoneType.Battlefield, you);
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        var stack = game.Services.Stack;
        var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        Assert.Same(you, Assert.IsType<TriggeredAbility>(original.Object).Controller);
        using (game.Game.EnterScope())
            Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, original, copier, game.Services.EventBus));
        game.Leave(kirk, ZoneType.Exile);

        await game.ResolveAsync();

        revealed.Select(e => (e.Player, e.Card)).Should().Equal((copier, copiedFind), (you, originalFind));
        copiedFind.Zone.Should().Be(ZoneType.Hand);
        originalFind.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(2, Kirk)]
    [InlineData(4, Kirk)]
    [InlineData(2, "Demonic Tutor")]
    [InlineData(4, "Demonic Tutor")]
    public async Task ThePrivatePickReplaysAndCanForkToADifferentCard(int seats, string name)
    {
        const int seed = 71;
        LiveTable Position()
        {
            var mana = name == Kirk ? new[] { "Plains", "Island", "Forest", "Forest" } : ["Swamp", "Swamp"];
            var caster = new Seat(Hand: [name], Battlefield: mana,
                Graveyard: [Enterprise], Library: ["Forest", "Island", "Plains", "Grizzly Bears"]);
            var table = seats == 4 ? LiveTable.Create(caster, new Seat(), new Seat(), new Seat())
                : LiveTable.Create(caster, new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, name);
        var firstPick = name == Kirk ? Enterprise : "Grizzly Bears";
        var observations = new List<EventEnvelope>();
        using var subscription = live.SubscribeEnvelopes(observations.Add);
        GameSnapshot? saved = null;
        PromptDto? picked = null;
        string? atSave = null, resolved = null;
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)))
            {
                picked = prompt;
                atSave = Print(live);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) resolved ??= Print(live);
        };
        table.LibraryPickAnswer = prompt => new ChooseLibraryPickCommand(
            prompt.Candidates!.First(card => card.Name == firstPick).InstanceId);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)));

        table.Problems.Should().BeEmpty();
        picked.Should().NotBeNull();
        picked!.PlayerId.Should().Be(table.Alice.Id);
        table.Prompts.Where(prompt => prompt.PlayerId != table.Alice.Id).Should().OnlyContain(prompt => prompt.LibraryView == null);
        var searched = observations.Single(e => e.Public.Type == nameof(ZonesSearchedEvent));
        searched.PerPlayer.Should().BeNull();
        searched.Public.Payload.EnumerateObject().Select(field => field.Name)
            .Should().BeEquivalentTo("playerId", "library", "graveyard");
        searched.Public.Payload.GetProperty("library").GetBoolean().Should().BeTrue();
        searched.Public.Payload.GetProperty("graveyard").GetBoolean().Should().Be(name == Kirk);
        resolved.Should().NotBeNull().And.NotBe(atSave);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var replay = await Restore(snapshot, Position, seed, atSave!, picked, firstPick);
        var fork = await Restore(snapshot, Position, seed, atSave!, picked, name == Kirk ? null : "Island");
        replay.Should().Be(resolved);
        fork.Should().NotBe(replay);
    }

    [Theory]
    [InlineData(Kirk, 1, true)]
    [InlineData("Demonic Tutor", 1, true)]
    [InlineData("Demonic Tutor", 1, false)]
    [InlineData("Fabricate", 1, true)]
    [InlineData("Fabricate", 1, false)]
    [InlineData("Mystical Tutor", 1, true)]
    [InlineData("Mystical Tutor", 1, false)]
    [InlineData("Cultivate", 1, true)]
    [InlineData("Cultivate", 1, false)]
    [InlineData("Cultivate", 2, true)]
    [InlineData("Cultivate", 2, false)]
    public async Task ADepartureDuringAPickOnlyStopsTheDepartingPlayersSearch(string name, int afterPick, bool casterLeaves)
    {
        var library = name == Kirk ? new[] { "Forest", "Plains" }
            : Enumerable.Repeat(name switch { "Cultivate" => "Forest", "Fabricate" => "Sphere of the Suns", _ => "Opt" }, 12).ToArray();
        var mana = name == "Demonic Tutor" ? new[] { "Swamp", "Swamp" } : ["Plains", "Island", "Forest", "Forest"];
        var table = LiveTable.Create(new Seat(Hand: [name], Battlefield: mana,
            Graveyard: [Enterprise], Library: library), new Seat(), new Seat(), new Seat());
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, name);
        var departing = casterLeaves ? table.Alice : table.Bob;
        PromptDto? abandoned = null;
        Task? concession = null;
        table.CancelPrompt = prompt => ReferenceEquals(prompt, abandoned);
        var picks = 0;
        table.Observe = prompt =>
        {
            if (concession is not null || !prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand))
                || ++picks != afterPick) return;
            if (casterLeaves) abandoned = prompt;
            concession = live.ConcedeAsync(departing.Id);
        };
        var found = new List<CardRevealedEvent>();
        var shuffles = new List<LibraryShuffledEvent>();
        live.EventBus.Subscribe<CardRevealedEvent>(found.Add);
        live.EventBus.Subscribe<LibraryShuffledEvent>(e =>
        {
            if (e.Player == table.Alice && e.Reason != "game-start") shuffles.Add(e);
        });

        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)));

        table.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        departing.IsInGame.Should().BeFalse();
        found.Should().HaveCount(casterLeaves || name == "Demonic Tutor" ? 0 : name == "Cultivate" ? 2 : 1);
        shuffles.Should().HaveCount(casterLeaves ? 0 : 1);
    }

    // CR 701.23a, b. The searcher looks at every card of the library even where none matches, and nobody else does.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASearchWithNoMatchStillShowsTheLibraryToItsSearcher(int seats)
    {
        foreach (var (spell, land, sources) in new[]
        {
            ("Mystical Tutor", "Island", 1), ("Worldly Tutor", "Forest", 1), ("Enlightened Tutor", "Plains", 1),
            ("Loyal Tutor", "Plains", 1), ("Personal Tutor", "Island", 1), ("Sylvan Tutor", "Forest", 1),
            ("Cultivate", "Forest", 3), ("Kodama's Reach", "Forest", 3),
        })
        {
            var caster = new Seat(Hand: [spell], Battlefield: [.. Enumerable.Repeat(land, sources)],
                Library: [.. Enumerable.Repeat("Urza's Mine", 12)], Wastes: 0);
            var table = seats == 4 ? LiveTable.Create(caster, new Seat(), new Seat(), new Seat())
                : LiveTable.Create(caster, new Seat());
            using var live = table.Facade;
            var source = table.In(table.Alice, ZoneType.Hand, spell);
            Guid[] library = [];
            table.Observe = prompt =>
            {
                if (prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)))
                    library = [.. table.Alice.Zones.Library.GetCards().Cast<Card>().Select(card => card.InstanceId)];
            };
            var shuffles = new List<LibraryShuffledEvent>();
            live.EventBus.Subscribe<LibraryShuffledEvent>(e =>
            {
                if (e.Reason != "game-start") shuffles.Add(e);
            });

            await table.RunAsync(table.InMain(() => LiveTable.Cast(source)));

            table.Problems.Should().BeEmpty(spell);
            var look = table.Prompts.Where(prompt => prompt.LibraryView is not null).Should().ContainSingle(spell).Which;
            look.PlayerId.Should().Be(table.Alice.Id);
            look.Candidates.Should().BeEmpty(spell);
            look.ChoiceView!.Min.Should().Be(0);
            library.Should().NotBeEmpty();
            look.LibraryView!.Select(card => card.InstanceId).Should().Equal(library, spell);
            shuffles.Should().ContainSingle(spell).Which.Player.Should().BeSameAs(table.Alice);
        }
    }

    // CR 119.3, 608.2c, 704.5a. The life is lost after the search and is no price: at 2 life the spell resolves whole and
    // its controller loses the game. CR 701.23e: the card found is shown to nobody.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APrivateTutorResolvesAtTwoLifeAndItsControllerLoses(int seats)
    {
        foreach (var (spell, mana) in new[] { ("Vampiric Tutor", "B"), ("Imperial Seal", "B"), ("Cruel Tutor", "2B") })
        {
            var stock = new TestSeat(Deck: ["Swamp", "Swamp", "Swamp"]);
            var extra = seats == 4 ? stock : null;
            using var game = new TestGame(stock with { Life = 2 }, stock, extra, dave: extra, playersGame: true);
            var wanted = game.Place(game.Alice, "Opt", ZoneType.Library);
            var tops = new List<ICard>();
            game.Services.EventBus.Subscribe<LibraryShuffledEvent>(e => tops.Add(e.Player.Zones.Library.CardsView[0]));
            var reveals = game.Record<CardRevealedEvent>();
            game.Script(game.Alice).QueueLibraryPick(cards => cards.Single(card => card == wanted));

            await ScenarioKit.Cast(game, game.Alice, spell, mana);
            game.Alice.LifeTotal.Should().Be(2, spell);
            await game.ResolveAsync();

            tops.Should().Equal([wanted], spell);
            reveals.Should().BeEmpty(spell);
            game.Alice.LifeTotal.Should().Be(0, spell);
            game.Alice.HasLost.Should().BeTrue(spell);
            game.Bob.HasLost.Should().BeFalse(spell);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartureDuringSplitEntryOnlyStopsTheDepartingPlayersSearch(bool casterLeaves)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Cultivate"], Battlefield: ["Forest", "Forest", "Forest"],
            Library: Enumerable.Repeat("Wastes", 12).ToArray()), new Seat(), new Seat(), new Seat());
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, "Cultivate");
        live.Game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card.Owner == table.Alice && move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield,
            (move, _) => move,
            async (move, _, ctx) => await ctx.Decisions.MayAsync(table.Alice, ctx.Game, "Prevent this entry?",
                BotIntent.None, sourceName: null, ctx.Ct) ? null : move));
        var departing = casterLeaves ? table.Alice : table.Bob;
        PromptDto? abandoned = null;
        Task? concession = null;
        table.CancelPrompt = prompt => ReferenceEquals(prompt, abandoned);
        table.Observe = prompt =>
        {
            if (concession is not null || !prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))) return;
            abandoned = prompt;
            concession = live.ConcedeAsync(departing.Id);
        };
        var revealed = new List<ICard>();
        var hand = new List<ICard>();
        var shuffles = new List<LibraryShuffledEvent>();
        live.EventBus.Subscribe<CardRevealedEvent>(e => revealed.Add(e.Card));
        live.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Hand && revealed.Contains(e.Card)) hand.Add(e.Card);
        });
        live.EventBus.Subscribe<LibraryShuffledEvent>(e =>
        {
            if (e.Player == table.Alice && e.Reason != "game-start") shuffles.Add(e);
        });

        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)));

        table.Problems.Should().BeEmpty();
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);
        departing.IsInGame.Should().BeFalse();
        revealed.Should().HaveCount(2);
        hand.Should().Equal(casterLeaves ? [] : [revealed[1]]);
        shuffles.Should().HaveCount(casterLeaves ? 0 : 1);
    }

    [Fact]
    public async Task ADepartedControllerDoesNotSearchFromAWaitingTrigger()
    {
        var stock = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(stock, stock, stock, dave: stock, playersGame: true);
        game.Place(game.Alice, Enterprise, ZoneType.Graveyard);
        game.Enter(game.Alice, Kirk);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        var searches = game.Record<ZonesSearchedEvent>();
        var reveals = game.Record<CardRevealedEvent>();

        game.Game.Leave(game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();

        game.Services.Stack.IsEmpty.Should().BeTrue();
        searches.Should().BeEmpty();
        reveals.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task OneLimitAcrossBothZonesAllowsSeveralPicksAtAnyLibrarySize(int size)
    {
        using var game = new TestGame();
        var you = game.Alice;
        for (var i = 0; i < size; i++)
            game.Place(you, "Forest", ZoneType.Library);
        var grave = game.Place(you, "Plains", ZoneType.Graveyard);
        var other = game.Place(you, "Island", ZoneType.Graveyard);
        var search = new EffectDef.SearchForLands(ObjectFilter.Is(CardType.Land), FoundLandsGo.IntoYourHand)
        {
            Zones = SearchZones.Library | SearchZones.Graveyard,
            Count = 2,
            ConditionalShuffle = true,
        };
        var spell = MakeSpell(game, search);
        game.Script(you).QueueMode(0);
        game.Script(you).QueueLibraryPick(offered =>
        {
            offered.Should().HaveCount(size + 2);
            return grave;
        });
        game.Script(you).QueueLibraryPick(offered => size > 0 ? offered.First(card => card.Zone == ZoneType.Library) : other);
        var revealed = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        (await game.CastAsync(you, spell)).Should().BeTrue();
        await game.ResolveAsync();

        revealed.Select(e => e.From).Should().Equal(ZoneType.Graveyard, size > 0 ? ZoneType.Library : ZoneType.Graveyard);
        you.Zones.Hand.GetCards().Should().HaveCount(2);
        shuffles.Should().ContainSingle();
    }

    [Theory]
    [InlineData(". If you search your library this way, shuffle", 0)]
    [InlineData(", then shuffle", 1)]
    public async Task AGraveyardFirstUpToSearchAllowsFewerAndFollowsThePrintedShuffle(string shuffle, int times)
    {
        var search = Assert.IsType<EffectDef.SearchForLands>(QualifiedSearchWords.Read(
            "Search your graveyard and/or library for up to five Doctor cards, reveal them, then put them into your hand" + shuffle));
        using var game = new TestGame();
        var you = game.Alice;
        var doctor = game.Place(you, "The First Doctor", ZoneType.Graveyard);
        var spell = MakeSpell(game, search);
        game.Script(you).QueueMode(2);
        game.Script(you).QueueLibraryPick(offered =>
        {
            Assert.Same(doctor, Assert.Single(offered));
            return null;
        });
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        (await game.CastAsync(you, spell)).Should().BeTrue();
        await game.ResolveAsync();

        doctor.Zone.Should().Be(ZoneType.Graveyard);
        reveals.Should().BeEmpty();
        shuffles.Should().HaveCount(times);
    }

    // CR 712.6a: in the library and graveyard, a double-faced card has its front face's characteristics.
    [Theory]
    [InlineData("Delver of Secrets", true)]
    [InlineData("Insectile Aberration", false)]
    public async Task ASearchByNameReadsTheFaceThatHasCharacteristicsInTheZone(string wanted, bool finds)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var delver = game.Place(you, "Delver of Secrets", ZoneType.Graveyard);
        var spell = MakeSpell(game, new EffectDef.SearchForLands(ObjectFilter.Named(wanted), FoundLandsGo.IntoYourHand)
        {
            Zones = SearchZones.Library | SearchZones.Graveyard,
            ConditionalShuffle = true,
        });
        game.Script(you).QueueMode(2);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        await game.ResolveAsync();

        delver.Zone.Should().Be(finds ? ZoneType.Hand : ZoneType.Graveyard);
    }

    [Fact]
    public async Task TheObjectFoundInTheGraveyardRemainsItsOwnersCommanderInHand()
    {
        using var game = new TestGame(new(Commanders: ["Isamaru, Hound of Konda"]),
            new(Commanders: ["Ragavan, Nimble Pilferer"]), format: GameFormat.Commander);
        var commander = (Card)game.CommandersOf(game.Alice).Single();
        game.Script(game.Alice).OtherOptionalAnswer = () => false;
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Graveyard);
        await game.ResolveAsync();
        commander.Zone.Should().Be(ZoneType.Graveyard);
        var graveyardObject = commander.Ref;
        var spell = MakeSpell(game, new EffectDef.SearchForLands(ObjectFilter.Named(commander.Name), FoundLandsGo.IntoYourHand)
        {
            Zones = SearchZones.Library | SearchZones.Graveyard,
            ConditionalShuffle = true,
        });
        game.Script(game.Alice).QueueMode(2);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        commander.Zone.Should().Be(ZoneType.Hand);
        commander.Ref.Should().NotBe(graveyardObject);
        game.Game.Commanders.IsCommander(commander).Should().BeTrue();
    }

    [Theory]
    [InlineData("a card named Mind Stone", true)]
    [InlineData("a card named Mind Stone or a card named Sol Ring", false)]
    [InlineData("a card named Mind Stone or an artifact card", false)]
    public void WordsAfterTheNameAreNotTakenForPartOfIt(string sought, bool reads) =>
        (QualifiedSearchWords.Read($"search your library and/or graveyard for {sought}, reveal it, and put it into your hand, then shuffle")
            is not null).Should().Be(reads);

    private static Card MakeSpell(TestGame game, EffectDef.SearchForLands search) =>
        game.Place(game.Alice, (Card)DefinitionBuild.Build(CardDefinition.Sorcery("Fixture Search", "{0}")
            .Spell(static _ => { }, search).Build(), game.Alice), ZoneType.Hand);

    private static async Task<string> Restore(GameSnapshot snapshot, Func<LiveTable> position, int seed,
        string expectedBefore, PromptDto expectedPrompt, string? choose)
    {
        static string Print(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => position().Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        Print(restored).Should().Be(expectedBefore);
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var newer)) prompt = newer;
        prompt.ExpectedKinds.Should().Equal(expectedPrompt.ExpectedKinds);
        prompt.Candidates!.Select(card => card.InstanceId).Should().Equal(expectedPrompt.Candidates!.Select(card => card.InstanceId));
        var card = prompt.Candidates!.First(c => choose is null ? c.Zone == nameof(ZoneType.Library) : c.Name == choose);
        await restored.SubmitAsync(new ChooseLibraryPickCommand(card.InstanceId) { PlayerId = prompt.PlayerId })
            .WaitAsync(HangGuard.Bound);
        while (!(await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound))
            .ExpectedKinds.Contains(nameof(PassPriorityCommand))) { }
        return Print(restored);
    }
}
