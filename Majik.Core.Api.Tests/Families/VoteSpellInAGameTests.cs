using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 701.38, 701.20, 701.24d, 608.2c. Selvala's Stampede in real games: the public vote, the creature cards
/// revealed and put in together for the wild votes, and the permanent cards put in together from hand for the free votes.
/// The vote itself is proved by <c>VoteInAGameTests</c>.</summary>
[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(VoteSpellFamily.FamilyName)]
public sealed class VoteSpellInAGameTests
{
    private const string Stampede = "Selvala's Stampede";
    private const string Wild = "wild";
    private const string Free = "free";
    private const string Bears = "Grizzly Bears";
    private const string Giant = "Hill Giant";
    private static readonly VoteSpellFamily Family = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryClaimPutsTheCreaturesAndThenTheHandCardInAtThreeSeats(string name)
    {
        CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, 3).Should().BeEmpty();
        using var table = new Table(3);
        var bears = table.OnTop(Bears);
        var miss = table.OnTop("Forest");
        var giant = table.OnTop(Giant);
        var held = table.Hand(Bears);
        var rest = table.Hand("Shock");
        table.Votes(Wild, Wild, Free);
        table.Picks(held);
        var moves = table.Game.Record<CardMovedEvent>();
        var batches = table.Game.Record<CardsMovedTogetherEvent>();
        var shuffles = table.Game.Record<LibraryShuffledEvent>();

        await table.Resolve(name);

        foreach (var card in new Card[] { bears, giant, held }) card.Zone.Should().Be(ZoneType.Battlefield);
        miss.Zone.Should().Be(ZoneType.Library);
        rest.Zone.Should().Be(ZoneType.Hand);
        shuffles.Should().ContainSingle();
        batches.Should().ContainSingle(batch => batch.Moves.Moves.Count(move =>
            move.ToZone == ZoneType.Battlefield && move.FromZone == ZoneType.Library) == 2);
        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield && move.FromZone != ZoneType.Stack)
            .Select(move => move.FromZone).ToArray();
        entries.Should().Equal(ZoneType.Library, ZoneType.Library, ZoneType.Hand);
    }

    [Fact]
    public async Task WithOnlyWildVotesThereIsNoHandPrompt()
    {
        using var table = new Table(2);
        var bears = table.OnTop(Bears);
        var held = table.Hand(Giant);
        table.Votes(Wild, Wild);

        await table.Resolve();

        bears.Zone.Should().Be(ZoneType.Battlefield);
        held.Zone.Should().Be(ZoneType.Hand);
        table.HandPrompts.Should().BeEmpty();
    }

    [Fact]
    public async Task WithOnlyFreeVotesNothingIsRevealedAndTheLibraryIsStillShuffledOnce()
    {
        using var table = new Table(2);
        var bears = table.OnTop(Bears);
        var held = table.Hand(Giant);
        table.Votes(Free, Free);
        table.Picks(held);
        var revealed = table.Game.Record<CardRevealedEvent>();
        var shuffles = table.Game.Record<LibraryShuffledEvent>();

        await table.Resolve();

        revealed.Should().BeEmpty();
        shuffles.Should().ContainSingle();
        bears.Zone.Should().Be(ZoneType.Library);
        held.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FewerCreatureCardsThanWildVotesRevealsTheWholeLibrary(bool anyCards)
    {
        using var table = new Table(3);
        var bears = anyCards ? table.OnTop(Bears) : null;
        if (anyCards)
        {
            table.OnTop("Forest");
            table.OnTop("Shock");
        }

        table.Votes(Wild, Wild, Wild);
        var revealed = table.Game.Record<CardRevealedEvent>();
        var shuffles = table.Game.Record<LibraryShuffledEvent>();

        await table.Resolve();

        revealed.Should().HaveCount(anyCards ? 3 : 0);
        shuffles.Should().ContainSingle();
        if (bears is not null) bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task TheRevealedCardsArePublicBeforeTheyMoveAndUnknownAfterTheShuffle()
    {
        using var table = new Table(3);
        var deep = table.OnTop(Giant);
        var bears = table.OnTop(Bears);
        var land = table.OnTop("Forest");
        table.Votes(Wild, Free, Free);
        var trace = new List<string>();
        table.Game.Services.EventBus.Subscribe<CardRevealedEvent>(e =>
        {
            trace.Add($"reveal {e.Card.Name}");
            // CR 701.20a: every seat sees every shown card, and no seat sees the next one.
            foreach (var viewer in table.Game.Players)
            {
                HiddenZoneReveals.GrantsSight(land, viewer).Should().BeTrue();
                HiddenZoneReveals.GrantsSight(bears, viewer).Should().BeTrue();
                HiddenZoneReveals.GrantsSight(deep, viewer).Should().BeFalse();
            }
        });
        table.Game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.FromZone == ZoneType.Library) trace.Add($"enter {e.Card.Name}");
        });
        table.Game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ => trace.Add("shuffle"));

        await table.Resolve();

        trace.Should().Equal("reveal Forest", "reveal Grizzly Bears", "enter Grizzly Bears", "shuffle");
        HiddenZoneReveals.HasLiveGrant(land).Should().BeFalse("the shuffle ends what was shown (CR 701.20d)");

        bears.Zone.Should().Be(ZoneType.Battlefield);
        deep.Zone.Should().Be(ZoneType.Library);
    }

    [Fact]
    public async Task CreaturesRevealedTogetherSeeEachOtherAndTriggersWaitForTheSpellToFinish()
    {
        using var table = new Table(3);
        var first = table.OnTop("Soul Warden");
        var second = table.OnTop("Soul Warden");
        var held = table.Hand(Bears);
        table.Votes(Wild, Wild, Free);
        var lifeAtChoice = -1;
        var stackAtChoice = -1;
        table.Game.Script(table.You).QueueChoice(_ =>
        {
            lifeAtChoice = table.You.LifeTotal;
            stackAtChoice = table.Game.Services.Stack.Count;
            return [held];
        });

        await table.Resolve();

        first.Zone.Should().Be(ZoneType.Battlefield);
        second.Zone.Should().Be(ZoneType.Battlefield);
        lifeAtChoice.Should().Be(20);
        stackAtChoice.Should().Be(0, "no trigger goes on the stack until the spell has resolved (CR 603.3)");
        // Each Warden saw the other, and both saw the Bears.
        table.You.LifeTotal.Should().Be(24);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task TheFreeVotesPutInUpToThatManyPermanentCards(int take)
    {
        using var table = new Table(3);
        var cards = new[] { table.Hand("Forest"), table.Hand(Bears), table.Hand(Giant), table.Hand("Shock") };
        table.Votes(Free, Free, Free);
        var offered = new List<object>();
        table.Game.Script(table.You).QueueChoice(candidates =>
        {
            offered.AddRange(candidates);
            return candidates.Take(take).ToList();
        });

        await table.Resolve();

        offered.Should().BeEquivalentTo(cards.Take(3));
        cards.Take(take).Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
        cards.Skip(take).Should().OnlyContain(card => card.Zone == ZoneType.Hand);
    }

    [Fact]
    public async Task AnEmptyHandGivesNoPrompt()
    {
        using var table = new Table(2);
        table.Votes(Free, Free);

        await table.Resolve();

        table.HandPrompts.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHandAuraCanEnchantARevealedCreatureButNotOneFromItsOwnBatch(bool wildVote)
    {
        using var table = new Table(3);
        var revealed = table.OnTop(Bears);
        var aura = table.Hand("Pacifism");
        var held = table.Hand(Giant);
        table.Votes(wildVote ? Wild : Free, Free, Free);
        table.Picks(aura, held);

        await table.Resolve();

        held.Zone.Should().Be(ZoneType.Battlefield);
        aura.Zone.Should().Be(wildVote ? ZoneType.Battlefield : ZoneType.Hand);
        if (wildVote) ((Permanent)aura).AttachedTo.Should().BeSameAs(revealed);
    }

    [Fact]
    public async Task ACreatureThatMayNotEnterFromALibraryIsStillRevealedCountedAndShuffled()
    {
        using var table = new Table(2);
        table.Game.Place(table.Bob, "Grafdigger's Cage");
        var deep = table.OnTop(Giant);
        var bears = table.OnTop(Bears);
        table.Votes(Wild, Free);
        var revealed = table.Game.Record<CardRevealedEvent>();
        var shuffles = table.Game.Record<LibraryShuffledEvent>();

        await table.Resolve();

        revealed.Select(e => e.Card.Name).Should().Equal(Bears);
        bears.Zone.Should().Be(ZoneType.Library);
        deep.Zone.Should().Be(ZoneType.Library);
        shuffles.Should().ContainSingle();
    }

    [Fact]
    public async Task AChoiceMadeAsACreatureEntersIsAskedForEachOfTheBatch()
    {
        using var table = new Table(2);
        var first = table.OnTop("Adaptive Automaton");
        var second = table.OnTop("Adaptive Automaton");
        table.Votes(Wild, Wild);
        var asked = 0;
        table.Game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision.Context.Entering is not null) asked++;
        };

        await table.Resolve();

        first.Zone.Should().Be(ZoneType.Battlefield);
        second.Zone.Should().Be(ZoneType.Battlefield);
        asked.Should().Be(2);
    }

    // CR 614.12, 614.1c. A noncreature enchantment put in from hand makes its entry choice: the route asks it.
    [Fact]
    public async Task AnEnchantmentPutInFromHandMakesItsEntryChoice()
    {
        using var table = new Table(3);
        var resolve = table.Hand("Outpost Siege");
        table.Votes(Free, Free, Free);
        table.Picks(resolve);
        var asked = 0;
        table.Game.Services.Decisions.Decided += entry =>
        {
            if (ReferenceEquals(entry.Decision.Context.Entering, resolve)) asked++;
        };

        await table.Resolve();

        resolve.Zone.Should().Be(ZoneType.Battlefield);
        asked.Should().Be(1);
    }

    [Theory]
    [InlineData("vote")]
    [InlineData("hand")]
    [InlineData("opponent-hand")]
    public async Task AConcessionLeavesTheCountsAsTheyWere(string when)
    {
        using var table = new Table(3);
        var bears = table.OnTop(Bears);
        var held = table.Hand(Giant);
        var other = table.Hand(Bears);
        if (when == "vote")
        {
            table.Says(table.You, Wild);
            table.Says(table.Bob, Wild, () => table.Concede(table.You));
            table.Says(table.Bob, Wild);
            table.Says(table.Carol, Wild);
        }
        else
        {
            table.Votes(Wild, Free, Free);
            table.Game.Script(table.You).QueueChoice(_ =>
            {
                table.Concede(when == "hand" ? table.You : table.Bob);
                return [held, other];
            });
        }

        await table.Resolve();

        if (when == "opponent-hand")
        {
            bears.Zone.Should().Be(ZoneType.Battlefield);
            held.Zone.Should().Be(ZoneType.Battlefield);
            other.Zone.Should().Be(ZoneType.Battlefield);
        }
        else
        {
            table.You.HasLost.Should().BeTrue();
            held.Zone.Should().NotBe(ZoneType.Battlefield);
            other.Zone.Should().NotBe(ZoneType.Battlefield);
        }
    }

    // CR 614.1a, 614.6. The entry is replaced: the cards are exiled, and the library is still shuffled once.
    [Fact]
    public async Task ACardWhoseEntryIsReplacedGoesWhereTheReplacementSays()
    {
        using var table = new Table(2);
        table.Game.Place(table.Bob, "Containment Priest");
        var bears = table.OnTop(Bears);
        var held = table.Hand(Giant);
        table.Votes(Wild, Free);
        table.Picks(held);
        var shuffles = table.Game.Record<LibraryShuffledEvent>();

        await table.Resolve();

        bears.Zone.Should().Be(ZoneType.Exile);
        held.Zone.Should().Be(ZoneType.Exile);
        shuffles.Should().ContainSingle();
    }

    // CR 707.10. The copy resolves first with a vote of its own; the original then votes again.
    [Fact]
    public async Task ACopyOfTheSpellVotesAndPaysOutForItself()
    {
        using var table = new Table(2);
        var deep = table.OnTop(Giant);
        var bears = table.OnTop(Bears);
        var held = table.Hand("Forest");
        table.Votes(Wild, Free);
        table.Picks(held);
        table.Votes(Wild, Wild);
        var shuffles = table.Game.Record<LibraryShuffledEvent>();
        await ScenarioKit.Cast(table.Game, table.You, Stampede, "4GG");
        var spell = (Spell)table.Game.Services.Stack.Top!;
        using (table.Game.Game.EnterScope())
            Majik.Core.Services.SpellCopier.PushCopyOfTopSpell(table.Game.Services.Stack, spell);

        await table.Game.ResolveAsync();

        foreach (var card in new Card[] { deep, bears, held }) card.Zone.Should().Be(ZoneType.Battlefield);
        shuffles.Should().HaveCount(2);
    }

    // CR 104.3a, 800.4a. Real prompts: a player leaves while the hand choice, or a creature's entry choice, is open.
    [Theory]
    [InlineData("hand", 0)]
    [InlineData("hand", 1)]
    [InlineData("entry", 0)]
    [InlineData("entry", 1)]
    public async Task APlayerWhoLeavesAtAnOpenPromptLeavesTheOthersPlaying(string at, int leaver)
    {
        var mine = new Seat(Hand: [Stampede, Giant], Battlefield: Lands(),
            Library: [at == "entry" ? "Adaptive Automaton" : Bears, "Forest"]);
        using var live = LiveTable.Create(mine, new Seat(), new Seat()).Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Stampede);
        var giant = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Giant);
        var revealed = live.Alice.Zones.Library.CardsView.OfType<Creature>().Single();
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(5));
        Task? leaving = null;
        var voted = 0;
        var pending = await Next(prompts);
        for (var i = 0; i < 96; i++)
        {
            if (leaving is not null && (leaver == 0 ? live.Alice.HasLost && pending.PlayerId != live.Alice.Id
                : spell.Zone == ZoneType.Graveyard)) break;
            var isVote = pending.ChoiceOptions?.Any(option => option.Label == Wild) == true;
            var isHand = !isVote && pending.ChoiceOptions?.Any(option => option.Label == Giant) == true;
            var isEntry = voted == 3 && !isVote && !isHand && spell.Zone == ZoneType.Stack;
            if (leaving is null && (at == "hand" ? isHand : isEntry))
            {
                leaving = live.ConcedeAsync(live.Seats[leaver].Id);
                // An entry question is withdrawn and asked again on the board without the leaver.
                if (leaver == 0 || isEntry)
                {
                    pending = await Next(prompts);
                    continue;
                }
            }

            GameCommand command = isVote ? Choose(pending, voted++ == 0 ? Wild : Free)
                : isHand ? Choose(pending, Giant)
                : isEntry ? new ChoiceCommand(pending.ChoiceView!.Kind, [pending.ChoiceOptions![0].Id])
                : pending.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true ? LiveTable.Cast(spell)
                : pending.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, pending);
            pending = await Answer(live, prompts, pending, command);
        }

        leaving.Should().NotBeNull("the prompt was reached");
        await leaving!.WaitAsync(HangGuard.Bound);
        live.Seats.Select(seat => seat.HasLost).Should().Equal(leaver == 0, leaver == 1, false);
        if (leaver == 0)
        {
            giant.Zone.Should().NotBe(ZoneType.Battlefield);
        }
        else
        {
            giant.Zone.Should().Be(ZoneType.Battlefield);
            revealed.Zone.Should().Be(ZoneType.Battlefield);
        }
    }

    [Fact]
    public async Task ASimulationForkResolvingTheSpellLeavesTheLiveGameUntouched()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Stampede, Giant], Battlefield: Lands(), Library: [Bears]), new Seat());
        using var live = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, Stampede);
        var before = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
        // The copy needs the card repository to build a sorcery's spell.
        var script = new ScriptedAgent { PlainAnswers = true };
        var fork = SandboxGame.From(live.Seats, new GameRandom(1),
            player => player.Id == table.Alice.Id ? script : new ScriptedAgent { PlainAnswers = true },
            liveStack: live.LiveStack, cardRepo: EmbeddedCardRepository.Shared);
        var alice = fork.State.PlayerFor(table.Alice);
        var copy = (Card)fork.State.CardMap[spell.InstanceId];
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.CastSpell(copy, []));
        var moves = new List<CardMovedEvent>();
        fork.Bus.Subscribe<CardMovedEvent>(moves.Add);

        await fork.ResumeAsync(PhaseStateType.PreCombatMain, alice, turnNumber: 1, maxTurns: 1);

        copy.Zone.Should().Be(ZoneType.Graveyard);
        moves.Should().Contain(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == Bears);
        StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount).Should().Be(before);
        spell.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AGameSavedAtEachVoteAndAtTheHandChoiceReplaysTheSame(int seats)
    {
        const int seed = 348769476 % 100_000;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Stampede);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var pending = await Next(prompts);
        var saves = new List<(PromptDto Prompt, GameSnapshot Saved)>();
        var voted = 0;
        for (var i = 0; i < 96 && spell.Zone != ZoneType.Graveyard; i++)
        {
            var isVote = pending.ChoiceOptions?.Any(option => option.Label == Wild) == true;
            var isHand = !isVote && pending.ChoiceOptions?.Any(option => option.Label == Giant) == true;
            if (isVote || isHand)
                saves.Add((pending, JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!));
            GameCommand command;
            if (isVote)
                command = Choose(pending, voted++ % 2 == 0 ? Wild : Free);
            else if (isHand)
                command = Choose(pending, Giant);
            else if (pending.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true)
                command = LiveTable.Cast(spell);
            else if (pending.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else
                command = SnapshotReplayTests.NextCommand(live, pending);
            pending = await Answer(live, prompts, pending, command);
        }

        spell.Zone.Should().Be(ZoneType.Graveyard);
        saves.Should().HaveCount(seats + 1, "each vote and the hand choice");
        var expected = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
        for (var from = 0; from < saves.Count; from++)
        {
            var repeated = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saves[from].Saved, () => Position(seats),
                game => game.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var restored = await Next(repeated);
            while (repeated.Reader.TryRead(out var later)) restored = later;
            restored.PlayerId.Should().Be(saves[from].Prompt.PlayerId);
            restored.Label.Should().Be(saves[from].Prompt.Label);
            var count = from;
            for (var i = 0; i < 32 && replay.Alice.Zones.Graveyard.CardsView.All(card => card.Name != Stampede); i++)
            {
                var isVote = restored.ChoiceOptions?.Any(option => option.Label == Wild) == true;
                var command = isVote ? Choose(restored, count++ % 2 == 0 ? Wild : Free)
                    : restored.ChoiceOptions is not null ? Choose(restored, Giant)
                    : SnapshotReplayTests.NextCommand(replay, restored);
                restored = await Answer(replay, repeated, restored, command);
            }

            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
                .Should().Be(expected, $"replay from save {from}");
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SeededBotGamesWithTheSpellFinish(int seats)
    {
        using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null, seed: 7);
        foreach (var player in game.Players)
        {
            game.SetAgent(player, new Majik.Bot.BotPlayerAgent(player, new Majik.Bot.BotConfig("Default", RandomSeed: 7)));
            foreach (var name in Lands()) game.Place(player, name);
            foreach (var name in new[] { Bears, Giant, "Forest", Bears, Giant, "Forest" })
                game.Place(player, name, ZoneType.Library);
        }

        var spell = game.Place(game.Alice, Stampede, ZoneType.Hand);
        game.Place(game.Alice, Giant, ZoneType.Hand);
        using var faults = EngineDiagnostics.Collect();

        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 4);

        faults.Faults.Should().BeEmpty();
        spell.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static string[] Lands() => Enumerable.Repeat("Forest", 6).ToArray();

    private static GameFacade Position(int seats)
    {
        Seat mine = new(Hand: [Stampede, Giant], Battlefield: Lands(), Library: [Bears, "Forest", Bears]);
        Seat other = new();
        return (seats == 3
            ? LiveTable.Create(mine, other, other)
            : LiveTable.Create(mine, other, other, other)).Facade;
    }

    private static GameCommand Choose(PromptDto prompt, string label) =>
        new ChoiceCommand(prompt.ChoiceView!.Kind,
            [prompt.ChoiceOptions!.First(option => option.Label == label).Id]);

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }

    private sealed class Table : IDisposable
    {
        public Table(int seats)
        {
            Game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
            Game.SetTurn(Game.Alice);
            Game.Services.Decisions.Decided += entry =>
            {
                if (entry.Decision is ChooseSome<ICard>) HandPrompts.Add(entry.Decision.Context.Prompt);
            };
        }

        public TestGame Game { get; }
        public Player You => Game.Alice;
        public Player Bob => Game.Bob;
        public Player Carol => Game.Players[2];
        public List<string> HandPrompts { get; } = [];

        public Card OnTop(string name)
        {
            var card = Game.Place(You, name, ZoneType.Library);
            You.Zones.Library.RemoveCard(card);
            You.Zones.Library.InsertCardAt(0, card);
            return card;
        }

        public Card Hand(string name) => Game.Place(You, name, ZoneType.Hand);

        public void Says(Player player, string option, Action? meanwhile = null) =>
            Game.Script(player).QueueChoice(_ =>
            {
                meanwhile?.Invoke();
                return [option];
            });

        /// <summary>The ballots, one per seat in turn order from the caster.</summary>
        public void Votes(params string[] votes)
        {
            var seats = Game.Players.ToArray();
            for (var i = 0; i < votes.Length; i++) Says(seats[i], votes[i]);
        }

        public void Picks(params Card[] cards) => Game.Script(You).QueueChoice(_ => cards);

        public void Concede(Player player) => _ = Game.Game.ConcedeWhenNextChecked(player);

        public async Task Resolve(string name = Stampede)
        {
            await ScenarioKit.Cast(Game, You, name, "4GG");
            await Game.ResolveAsync();
        }

        public void Dispose() => Game.Dispose();
    }
}
