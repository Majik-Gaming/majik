using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Choose an opponent at random that this creature didn't attack during your last combat. This creature attacks
/// that player this combat if able. If you can't choose an opponent this way, tap this creature." (CR 508.1d, 608.2d).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class RandomOpponentLastCombatInAGameTests
{
    private const string Hellkite = "Territorial Hellkite";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = "random-opponent-last-combat";

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task EachReadingAttacksSomeoneNewOrTapsItsSource(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    [Fact]
    public async Task EachChangeToItsWordsIsRefusedByTheGame()
    {
        var family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);
        var proof = new TriggeredLineProof();
        var runner = ProofRunner.For(proof);
        var original = Assert.Single(family.LinesOf(Hellkite), line => proof.PartitionOf(line.Reading) == Partition).Reading;
        var own = TriggeredPartitionGame.For(Partition)!.Mutations(original.Parameters[(Partition.Length + 1)..])
            .Select(line => original with { Parameters = Partition + ";" + line }).ToArray();
        own.Should().HaveCount(5).And.NotContain(original);
        foreach (var change in own)
            (await runner.Kills(original, change)).Should().BeTrue(change.Parameters);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheDeckBuiltHellkiteIsAcceptedAndAttacksInCommander(int seats)
    {
        CardPlayability.RefusedIn([Hellkite], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        var seat = new TestSeat(Deck: [Hellkite, .. Enumerable.Repeat("Mountain", 98)], Commanders: ["Dragonlord Atarka"]);
        using var game = new TestGame(seat, seat, seats >= 3 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var card = (Creature)you.Zones.Library.CardsView.Single(card => card.Name == Hellkite);
        game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Battlefield);

        game.SetTurn(you);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.NotSame(you, Assert.Single(Named(game, card)));
        Assert.False(card.IsTapped);
    }

    [Fact] // CR 508.1d — at two seats the one opponent is attacked every other combat; between them it taps.
    public async Task AtTwoSeatsItAttacksThenTapsThenAttacksAgain()
    {
        using var table = new Scene(2);

        await table.Play(2, 6);

        var (a, b) = (table.Game.Alice, table.Game.Bob);
        Assert.Equal([b.Name, "tapped", b.Name], table.Seen);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task ItNeverAttacksThePlayerItAttackedLastCombatAndReachesEveryOtherOpponent(int seats)
    {
        var reached = new HashSet<(string First, string Second)>();
        for (var seed = 1; seed <= 24; seed++)
        {
            using var table = new Scene(seats, seed);
            await table.Play(2, 2 + seats);

            var mine = table.Seen;
            Assert.Equal(2, mine.Count);
            Assert.NotEqual("tapped", mine[1]);
            Assert.NotEqual(mine[0], mine[1]);
            reached.Add((mine[0], mine[1]));
        }

        var opponents = seats - 1;
        Assert.Equal(opponents * (opponents - 1), reached.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAPlayerHasLeftTheChoiceIsAmongThoseStillInTheGame(bool theOneAttacked)
    {
        using var table = new Scene(3);
        var game = table.Game;
        await table.Play(2, 2);
        var first = game.Players.Single(player => player.Name == table.Seen[0]);
        var other = game.Players.Single(player => player != first && player != game.Alice);
        table.Concede(theOneAttacked ? first : other);

        await table.Play(5, 5);

        Assert.Equal(theOneAttacked ? other.Name : "tapped", table.Seen[^1]);
    }

    [Fact] // CR 400.7 — the trigger's creature is the one that attacked; the new object is neither tapped nor required.
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ASourceThatBlinkedWithTheTriggerWaitingIsNotTappedAndItsNewSelfHasNoHistory()
    {
        using var table = new Scene(2);
        var game = table.Game;
        var source = table.Creature;
        await table.Play(2, 2);
        source.Untap();
        game.SetTurn(game.Alice, turn: 4);
        game.Services.EventBus.Publish(new StepStartedEvent(StepStateType.BeginningOfCombat, game.Alice));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        game.Leave(source, ZoneType.Exile);
        game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield);

        await game.ResolveAsync();

        Assert.False(source.IsTapped);
        Assert.False(game.Services.Effects.HasDirectedAttack(source));
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Same(game.Bob, Assert.Single(Named(game, source)));
    }

    [Fact] // CR 603.3a — "your last combat" is the controller's: the thief's creature attacked nobody in theirs.
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task AStolenHellkiteReadsItsNewControllersLastCombat()
    {
        using var table = new Scene(3);
        var game = table.Game;
        await table.Play(2, 2);
        table.Creature.Untap();
        table.Creature.ChangeController(game.Carol);
        game.SetTurn(game.Carol, turn: 3);

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        var chosen = Assert.Single(Named(game, table.Creature));
        Assert.NotSame(game.Carol, chosen);
        Assert.False(table.Creature.IsTapped);
    }

    [Fact] // CR 707.2 — a token copy is another object and has attacked nobody.
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyHasNoHistoryOfItsOwn()
    {
        using var table = new Scene(2);
        var game = table.Game;
        await table.Play(2, 2);
        var copy = (Creature)Assert.Single(TokenFactory.CreateCopies(table.Creature, game.Alice, zones: game.Services.Zones));
        table.Creature.Untap();
        game.SetTurn(game.Alice, turn: 4);

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.True(table.Creature.IsTapped);
        Assert.False(copy.IsTapped);
        Assert.Same(game.Bob, Assert.Single(Named(game, copy)));
    }

    [Fact] // CR 701.26a — a creature already tapped is not tapped again.
    public async Task TheFallbackDoesNotTapATappedCreatureAgain()
    {
        using var table = new Scene(2);
        var game = table.Game;
        await table.Play(2, 2);
        if (!table.Creature.IsTapped) table.Creature.Tap();
        var taps = 0;
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(_ => taps++);
        game.SetTurn(game.Alice, turn: 4);

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.True(table.Creature.IsTapped);
        Assert.Equal(0, taps);
    }

    [Fact] // CR 614 — a diverted entry leaves nothing to trigger.
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AReplacementThatDivertsTheEntryLeavesNothingToTrigger()
    {
        using var game = new TestGame(carol: new());
        var source = (Creature)game.Place(game.Alice, Hellkite, ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == source && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        await game.EnterAsync(game.Alice, source);
        game.SetTurn(game.Alice);

        game.Services.EventBus.Publish(new StepStartedEvent(StepStateType.BeginningOfCombat, game.Alice));

        Assert.True(game.Services.Stack.IsEmpty);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    [Fact] // CR 508.1c, 508.1d — candidates exist, so it is not tapped even though no attack can be required.
    public async Task AnAttackThatCostsManaIsNotRequiredAndDoesNotTapIt()
    {
        using var game = new TestGame(carol: new());
        var source = (Creature)game.Place(game.Alice, Hellkite);
        game.Place(game.Bob, "Propaganda");
        game.Place(game.Carol, "Propaganda");
        game.SetTurn(game.Alice);

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.Single(Named(game, source));
        var request = new AttackRequest(game.Alice, [source], game.Players, game.Services.Effects,
            game.Services.AttackRestrictions);
        Assert.Empty(request.MustAttack);
        Assert.False(source.IsTapped);
    }

    [Theory] // Words close to these are another ability: none of them may be read as this one.
    [InlineData("didn't attack", "attacked")]
    [InlineData("your last combat", "your last turn")]
    [InlineData("your last combat", "their last combat")]
    [InlineData("an opponent at random", "an opponent")]
    [InlineData("choose an opponent at", "you may choose an opponent at")]
    [InlineData("on your turn", "on each player's turn")]
    [InlineData("This creature attacks", "Another creature attacks")]
    [InlineData("this creature didn't", "Territorial Hellkite didn't")]
    [InlineData("If you can't", "If you can")]
    [InlineData("tap this creature", "untap this creature")]
    [InlineData("tap this creature", "tap Territorial Hellkite")]
    [InlineData("tap this creature", "tap it")]
    [InlineData("tap this creature", "tap target creature")]
    [InlineData("tap this creature", "sacrifice this creature")]
    [InlineData("tap this creature", "tap this creature and draw a card")]
    public void ANearMissIsNotRead(string from, string to)
    {
        const string line = "At the beginning of combat on your turn, choose an opponent at random that this creature "
            + "didn't attack during your last combat. This creature attacks that player this combat if able. If you can't "
            + "choose an opponent this way, tap this creature.";
        var family = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName);
        LineReading? Read(string text) => family.Read(new CardEntity
        {
            Name = Hellkite, TypeLine = "Creature — Dragon", Layout = "normal", OracleText = text,
        }, text);

        Assert.NotNull(Read(line));
        Assert.Contains(from, line, StringComparison.Ordinal);
        Assert.Null(Read(line.Replace(from, to, StringComparison.Ordinal)));
    }

    [Fact] // CR 506.1 — an extra combat reads the one before it in the same turn, and an empty one clears the record.
    public async Task AnExtraCombatInTheSameTurnTapsItAndTheNextTurnItAttacksAgain()
    {
        using var table = new Scene(2);
        var game = table.Game;
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            // CR 701.26b. The empty combat leaves this creature untapped.
            if (step.StepType == StepStateType.EndOfCombat && table.Creature.IsTapped) table.Creature.Untap();
        });

        await table.Play(2, 4);

        Assert.Equal([game.Bob.Name, "tapped", game.Bob.Name], table.Seen);
    }

    [Fact] // CR 508.1d, 701.15b — the choice adds one requirement to those of goad.
    public async Task TheChoiceAddsToGoad()
    {
        using var game = new TestGame(carol: new());
        var source = (Creature)game.Place(game.Alice, Hellkite);
        Assert.True(game.Game.Goad(game.Bob, source));
        game.SetTurn(game.Alice);

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        var chosen = Assert.Single(Named(game, source));
        var request = new AttackRequest(game.Alice, [source], game.Players, game.Services.Effects,
            game.Services.AttackRestrictions);
        Assert.Same(source, Assert.Single(request.MustAttack));
        Assert.Equal(chosen == game.Bob ? 2 : 1, request.RequirementsObeyed(source, game.Bob));
        Assert.Equal(chosen == game.Carol ? 3 : 2, request.RequirementsObeyed(source, game.Carol));
    }

    [Fact] // CR 800.4a — the chosen player leaves before attackers: nothing is required and nothing is tapped.
    public async Task AChosenPlayerWhoLeavesBeforeAttackersTakesTheRequirementWithThem()
    {
        using var game = new TestGame(carol: new());
        var source = (Creature)game.Place(game.Alice, Hellkite);
        game.SetTurn(game.Alice);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var chosen = Assert.Single(Named(game, source));
        _ = game.Game.ConcedeWhenNextChecked(chosen);
        game.CheckStateBasedActions();

        var request = new AttackRequest(game.Alice, [source], game.Players, game.Services.Effects,
            game.Services.AttackRestrictions);

        Assert.Empty(request.MustAttack);
        Assert.False(source.IsTapped);
    }

    [Fact]
    public async Task AReplayRebuildsTheLastCombatAndRepeatsTheChoice()
    {
        const int seed = 880413;
        using var liveIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 5, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        // Turn 1 is Alice's, turn 5 her next: the trigger of that combat reads the first one.
        while (!(live.LiveStack.Top is TriggeredAbility && live.Game.TurnNumber == 5))
            prompt = await Answer(live, prompts, prompt, Command(live, prompt));
        var record = Record(live);
        record.Should().Contain("True");
        var before = Save(live);
        while (!live.LiveStack.IsEmpty)
            prompt = await Answer(live, prompts, prompt, new PassPriorityCommand());
        var chosen = LiveChoice(live);
        var after = Save(live);
        var expected = Fingerprint(live);

        foreach (var (snapshot, unresolved) in new[] { (before, true), (after, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            Assert.Equal(record, Record(replay));
            if (unresolved)
                while (!replay.LiveStack.IsEmpty)
                    restored = await Answer(replay, replayPrompts, restored, new PassPriorityCommand());
            Assert.Equal(chosen, LiveChoice(replay));
            Assert.Equal(expected, Fingerprint(replay));
        }
    }

    private static GameFacade Position() =>
        LiveTable.Create(new Seat(Battlefield: [Hellkite]), new Seat(), new Seat(), new Seat()).Facade;

    private static Creature Source(GameFacade facade) =>
        Assert.Single(facade.Alice.Zones.Battlefield.CardsView.OfType<Creature>(), card => card.Name == Hellkite);

    private static string LiveChoice(GameFacade facade) => Assert.Single(facade.Seats,
        seat => facade.Game.Services.Effects.DirectedAttacksObeyed(Source(facade), seat) == 1).Name;

    /// <summary>Whom Alice's creature attacked in Alice's last combat, seat by seat.</summary>
    private static string Record(GameFacade facade) => string.Join(",",
        facade.Seats.Select(seat => facade.Game.AttackedInLastCombatOf(facade.Alice, Source(facade).Ref, seat)));

    private static GameCommand Command(GameFacade facade, PromptDto prompt)
    {
        if (!prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)))
            return SnapshotReplayTests.NextCommand(facade, prompt);
        if (prompt.PlayerId != facade.Alice.Id) return new DeclareAttackersCommand([]);
        var source = Source(facade);
        var chosen = facade.Seats.SingleOrDefault(
            seat => facade.Game.Services.Effects.DirectedAttacksObeyed(source, seat) > 0);
        return new DeclareAttackersCommand(chosen is null ? [] : [new(source.InstanceId, chosen.Id)]);
    }

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);

    private static GameSnapshot Save(GameFacade facade) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }

    private static List<Player> Named(TestGame game, Permanent source) => game.Players
        .Where(player => game.Services.Effects.DirectedAttacksObeyed(source, player) > 0).ToList();

    /// <summary>A table with Alice's Hellkite, which attacks whom it is required to whenever Alice declares, and what each
    /// declaration step found: the player required, or the creature tapped.</summary>
    private sealed class Scene : IDisposable
    {
        public Scene(int seats, int seed = 1)
        {
            var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 12)]);
            Game = new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null, seed: seed);
            Creature = (Creature)Game.Place(Game.Alice, Hellkite);
            Game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
            {
                if (step.StepType != StepStateType.DeclareAttackers || step.Player != Game.Alice) return;
                Seen.Add(Named(Game, Creature) is [var chosen] ? chosen.Name : Creature.IsTapped ? "tapped" : "free");
            });
            for (var i = 0; i < 6; i++)
                Game.Script(Game.Alice).QueueAttackers(_ => Named(Game, Creature) is [var chosen]
                    ? new CombatPlan([new AttackerDeclaration(Creature, chosen)])
                    : CombatPlan.None);
        }

        public TestGame Game { get; }

        public Creature Creature { get; }

        public List<string> Seen { get; } = [];

        public Task Play(int turn, int last) => Game.PlayOnAsync(Game.Alice, turn, last);

        public void Concede(Player player)
        {
            _ = Game.Game.ConcedeWhenNextChecked(player);
            Game.CheckStateBasedActions();
        }

        public void Dispose() => Game.Dispose();
    }

    private sealed class RandomOpponentLastCombatGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override async Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Attack witness", "", 2, 2);
            if (frame is not null) definition.WithAbility(frame);
            var source = (Creature)game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
            await TwoCombats(game, game.Alice, source);
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            TwoCombats(game, table.You, (Creature)table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("combat on your turn", "your upkeep", StringComparison.Ordinal);
            yield return line.Replace("an opponent", "a player", StringComparison.Ordinal);
            yield return line.Replace("this combat if", "this turn if", StringComparison.Ordinal);
            yield return line.Replace(" that ~ didn't attack during your last combat", "", StringComparison.Ordinal);
            yield return line.Replace(" If you can't choose an opponent this way^ tap ~.", "", StringComparison.Ordinal);
        }

        /// <summary>A combat with an attack on the chosen player, then the controller's next: the filter leaves that
        /// player out, and with nobody left the source is tapped.</summary>
        private static async Task TwoCombats(TestGame game, Player you, Creature source)
        {
            Player? attacked = null;
            game.Script(you).QueueAttackers(_ =>
            {
                attacked = Assert.Single(Named(game, source));
                Assert.NotSame(you, attacked);
                var request = new AttackRequest(you, [source], game.Players, game.Services.Effects,
                    game.Services.AttackRestrictions);
                Assert.Same(source, Assert.Single(request.MustAttack));
                return new CombatPlan([new AttackerDeclaration(source, attacked)]);
            });
            game.SetTurn(you, turn: 2);
            await game.PlayOnAsync(you, 2, 2);
            Assert.NotNull(attacked);
            if (source.IsTapped) source.Untap();
            game.SetTurn(you, turn: 4);

            await game.BeginStepAsync(StepStateType.BeginningOfCombat);

            var others = game.Players.Where(player => player != you && player != attacked).ToList();
            if (others.Count == 0)
            {
                Assert.True(source.IsTapped);
                Assert.Empty(Named(game, source));
                return;
            }

            Assert.False(source.IsTapped);
            Assert.Contains(Assert.Single(Named(game, source)), others);
        }
    }
}
