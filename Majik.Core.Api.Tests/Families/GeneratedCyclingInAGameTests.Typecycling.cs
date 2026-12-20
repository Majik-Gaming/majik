using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Stack;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GeneratedCyclingInAGameTests
{
    private static readonly string[] TypecyclingCohort =
    [
        "Ash Barrens", "Chartooth Cougar", "Cold-Blooded Crew", "Elvish Aberration", "Free Borg Revolutionaries", "Horta",
        "Kree Sentinel", "Marvelous Melee", "Noble Templar", "Savage Land Dinosaur", "Shardless Outlander",
        "Shoreline Ranger", "Undulating Witness", "Vinelasher Adept", "Wirewood Guardian",
    ];

    public static IEnumerable<object[]> TypecyclingCards() => TypecyclingCohort.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(TypecyclingCards))]
    public async Task TheNamedCardKeepsItsCharacteristicsAndCanTypecycleAtThreeSeats(string name)
    {
        await new CharacteristicsInAGameTests().EveryCard_HasItsPrintedCharacteristics_AndCost(name);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var keyword = PrintedKeywordLines.Parse(row.OracleText)
            .Where(k => ZoneKeywords.Family(k.Name)?.Name == ZoneKeywords.Typecycling).Should().ContainSingle().Which;
        await ZoneKeywordLinesInAGameTests.Play(row, keyword, threeSeats: true);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheTypecyclingCohortHasCompleteRecordsAndIsPlayable(int seats)
    {
        CardPlayability.RefusedIn(TypecyclingCohort, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        foreach (var name in TypecyclingCohort)
            CardRecords.All[name].Lines.Should().OnlyContain(line => line.IsProved);
    }

    [Theory]
    [InlineData("Ash Barrens", "1", "Island", "Steam Vents", "Grizzly Bears")]
    [InlineData("Shoreline Ranger", "2", "Steam Vents", "Mountain", "Grizzly Bears")]
    [InlineData("Noble Templar", "2", "Sacred Foundry", "Mountain", "Grizzly Bears")]
    public async Task TypecyclingOffersOnlyCardsOfItsPrintedQuality(
        string name, string mana, string match, string decoy, string other)
    {
        using var game = new TestGame(alice: new(Deck: [decoy, other, match]), carol: new());
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var ability = ZoneKeywords.AbilitiesOf(card).Should().ContainSingle().Which;
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueLibraryPick(offered => offered.Single());
        var revealed = new List<(string Name, ZoneType Zone, bool Public)>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(e => revealed.Add((e.Card.Name, e.Card.Zone, e.Viewers is null)));
        var shuffled = game.Record<LibraryShuffledEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        var cycles = game.Record<CardCycledEvent>();

        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Graveyard);
        discards.Should().ContainSingle().Which.ForCycling.Should().BeTrue();
        cycles.Should().ContainSingle().Which.Card.Should().BeSameAs(card);
        revealed.Should().BeEmpty();
        shuffled.Should().BeEmpty();
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle().Which.Candidates.Select(c => c.Name).Should().Equal(match);
        revealed.Should().Equal((match, ZoneType.Library, true));
        shuffled.Should().ContainSingle(e => e.Player == game.Alice && e.CardCount == 2);
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be(match);
        draws.Should().BeEmpty();
        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse("the card is no longer in hand");
    }

    [Fact]
    public async Task HalflingcyclingMatchesACreatureSubtype()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Grizzly Bears", "Delighted Halfling"]));
        var definition = CardDefinition.Land("Typecycling fixture")
            .WithAbility(new CyclingDef(new CostDef.Mana("{4}"), new CyclingQuality.Subtype(Majik.Core.Cards.Types.CardSubtype.Halfling)))
            .Build();
        var card = (Card)DefinitionBuild.Build(definition, game.Alice);
        game.Place(game.Alice, card, ZoneType.Hand);
        game.AddMana(game.Alice, "4");

        (await game.ActivateAsync(game.Alice, Cycling(card))).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().ContainSingle().Which.Candidates.Select(c => c.Name)
            .Should().Equal("Delighted Halfling");
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Delighted Halfling");
    }

    [Theory]
    [InlineData(50, false)]
    [InlineData(50, true)]
    [InlineData(100, true)]
    [InlineData(100, false)]
    public async Task TypecyclingShufflesAfterAMiss_IncludingWhenThePlayerDeclinesAMatch(int size, bool hasMatches)
    {
        var deck = Enumerable.Range(0, size).Select(i => hasMatches && i % 2 == 0 ? "Island" : "Steam Vents").ToArray();
        using var game = new TestGame(alice: new(Deck: deck));
        var card = game.Place(game.Alice, "Ash Barrens", ZoneType.Hand);
        game.AddMana(game.Alice, "1");
        var offers = game.Script(game.Alice);
        if (hasMatches) offers.QueueLibraryPick(_ => null);
        var revealed = game.Record<CardRevealedEvent>();
        var shuffled = game.Record<LibraryShuffledEvent>();
        var draws = game.Record<CardDrawnEvent>();

        (await game.ActivateAsync(game.Alice, Cycling(card))).Should().BeTrue();
        await game.ResolveAsync();

        if (hasMatches)
            offers.LibraryPicksSeen.Should().ContainSingle().Which.Candidates.Should()
                .HaveCount(size / 2).And.OnlyContain(c => c.Name == "Island");
        else
            offers.LibraryPicksSeen.Should().ContainSingle().Which.Candidates.Should().BeEmpty();
        shuffled.Should().ContainSingle(e => e.Player == game.Alice && e.CardCount == size);
        draws.Should().BeEmpty();
        revealed.Should().BeEmpty();
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task AResumedLibraryChoiceKeepsThePaidCostAndFindsTheSameCard()
    {
        const int seed = 6105;
        LiveTable Position() => LiveTable.Create(new Seat(Hand: ["Ash Barrens"], Battlefield: ["Forest"],
            Library: ["Island", "Plains", "Steam Vents"]), new Seat(), new Seat());
        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        static bool Choosing(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand));

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var card = (Card)table.In(table.Alice, ZoneType.Hand, "Ash Barrens");
        var revealed = new List<CardRevealedEvent>();
        live.EventBus.Subscribe<CardRevealedEvent>(revealed.Add);
        GameSnapshot? saved = null;
        string? after = null;
        table.Observe = prompt =>
        {
            if (saved is null && Choosing(prompt))
            {
                card.Zone.Should().Be(ZoneType.Graveyard);
                saved = live.SaveSnapshot();
            }
            else if (saved is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                after ??= Fingerprint(live);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(card.InstanceId, Cycling(card).Id)));
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        after.Should().NotBeNull();
        var found = revealed.Should().ContainSingle().Which.Card;
        table.Alice.Zones.Hand.GetCards().Should().Contain(found);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var offer = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) offer = later;
        Choosing(offer).Should().BeTrue();
        await replay.SubmitAsync(new ChooseLibraryPickCommand(found.InstanceId) { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) next = later;
        next.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));

        Fingerprint(replay).Should().Be(after);
    }

    /// <summary>CR 401.2, 701.23a, 701.23b. Only the searching seat is asked and shown the library, and it is asked
    /// when no card qualifies. The other seats see a card only once it is revealed.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTheSearchingSeatIsShownTheLibrary(bool hasMatch)
    {
        string[] others = ["Mountain", "Sacred Foundry", "Grizzly Bears", "Darksteel Citadel"];
        var table = LiveTable.Create(new Seat(Hand: ["Shoreline Ranger"], Battlefield: ["Forest", "Forest"],
            Library: [.. others, .. others, .. hasMatch ? new[] { "Steam Vents" } : []]), new Seat(), new Seat());
        using var facade = table.Facade;
        var card = (Card)table.In(table.Alice, ZoneType.Hand, "Shoreline Ranger");
        var library = new List<Guid>();
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)))
                library.AddRange(table.Alice.Zones.Library.GetCards().Select(c => c.InstanceId));
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(card.InstanceId, Cycling(card).Id)));

        table.Problems.Should().BeEmpty();
        var asked = table.Prompts.Where(p => p.LibraryView is not null).Should().ContainSingle().Which;
        asked.PlayerId.Should().Be(table.Alice.Id);
        asked.SearchedLibraryOf.Should().Be(table.Alice.Id);
        asked.ChoiceView!.Min.Should().Be(0, "a search for a card with a stated quality may find nothing");
        asked.LibraryView!.Select(c => c.InstanceId).Should().Equal(library);
        asked.Candidates!.Select(c => c.Name).Distinct().Should().Equal(hasMatch ? ["Steam Vents"] : []);
        table.Prompts.Where(p => p.PlayerId != table.Alice.Id).Should().NotBeEmpty()
            .And.OnlyContain(p => p.LibraryView == null && p.SearchedLibraryOf == null);
    }

    [Fact]
    public async Task ASearcherCanConcedeWhileTheLibraryChoiceIsPending()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Ash Barrens"], Battlefield: ["Forest"]), new Seat(), new Seat());
        using var facade = table.Facade;
        var card = (Card)table.In(table.Alice, ZoneType.Hand, "Ash Barrens");
        var revealed = new List<CardRevealedEvent>();
        facade.EventBus.Subscribe<CardRevealedEvent>(revealed.Add);
        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (concession is not null || !prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand))) return false;
            concession = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(card.InstanceId, Cycling(card).Id)));
        concession.Should().NotBeNull();
        await concession!.WaitAsync(HangGuard.Bound);

        table.Problems.Should().BeEmpty();
        table.Alice.HasLost.Should().BeTrue();
        revealed.Should().BeEmpty();
        facade.LiveStack.GetAll().Should().BeEmpty();
        facade.Game.Services.Decisions.FallbacksTaken.Should().Be(0);
    }

    [Fact]
    public async Task NestedForksCanFindDifferentBasicLandsWithoutMutatingTheirParent()
    {
        using var game = new TestGame(alice: new(Deck: ["Island", "Plains", "Steam Vents"]), carol: new());
        var card = game.Place(game.Alice, "Ash Barrens", ZoneType.Hand);
        game.AddMana(game.Alice, "1");

        var parent = Fork(game.Game, "Island");
        var child = Fork(parent.Game, "Plains");
        var parentAlice = parent.State.PlayerFor(game.Alice);
        var childAlice = child.State.PlayerFor(parentAlice);
        await CycleIn(child, childAlice);
        childAlice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Plains");
        parentAlice.Zones.Hand.GetCards().Should().ContainSingle().Which.InstanceId.Should().Be(card.InstanceId);
        parentAlice.ManaPool.Total.Should().Be(1);
        await CycleIn(parent, parentAlice);
        parentAlice.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Island");
        game.Alice.Zones.Hand.GetCards().Should().Equal(card);
        game.Alice.ManaPool.Total.Should().Be(1);
        game.Alice.Zones.Library.GetCards().Should().HaveCount(3);

        static SandboxGame Fork(Majik.Core.Game.Game source, string wanted) => SandboxGame.From(
            source.Players, new GameRandom(6105), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueLibraryPick(cards => cards.Single(c => c.Name == wanted));
                return script;
            }, source.Services.Stack, source.Services.TurnState, EmbeddedCardRepository.Shared);

        static async Task CycleIn(SandboxGame fork, Player player)
        {
            var source = (Card)player.Zones.Hand.GetCards().Single();
            using var scope = fork.Driver.Open();
            (await fork.Driver.ActAsync(player, new PriorityAction.ActivateAbility(Cycling(source), []))).Should().BeTrue();
            await fork.Driver.PriorityRoundAsync();
            player.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.InstanceId == source.InstanceId);
            player.ManaPool.IsEmpty.Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATypecyclingCopySearchesForItsControllerWithoutAnotherPayment(bool ownerConcedes)
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), bob: new(Deck: ["Wastes"]), carol: new(Deck: ["Plains"]));
        await ScenarioKit.PutReplacement(game, game.Bob, "Leyline of the Void");
        var card = game.Place(game.Alice, "Ash Barrens", ZoneType.Hand);
        game.AddMana(game.Alice, "1");
        var cycles = game.Record<CardCycledEvent>();
        var discards = game.Record<DiscardedEvent>();
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();

        (await game.ActivateAsync(game.Alice, Cycling(card))).Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Exile);
        var stack = game.Services.Stack;
        OntoTheStack.CopyActivation(stack, (StackActivation)stack.Top!, game.Carol, game.Services.EventBus);
        var concession = ownerConcedes ? game.Game.ConcedeWhenNextChecked(game.Alice) : null;
        await game.ResolveAsync();
        if (concession is not null) await concession.WaitAsync(HangGuard.Bound);

        discards.Should().ContainSingle().Which.ForCycling.Should().BeTrue();
        cycles.Should().ContainSingle();
        reveals.Select(e => e.Card.Name).Should().Equal(ownerConcedes ? ["Plains"] : ["Plains", "Island"]);
        shuffles.Select(e => e.Player).Should().Equal(ownerConcedes ? [game.Carol] : [game.Carol, game.Alice]);
        game.Carol.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Plains");
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        stack.GetAll().Should().BeEmpty();
    }
}
