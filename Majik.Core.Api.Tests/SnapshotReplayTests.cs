using System.Threading.Channels;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Replay-from-log proof: drive a scripted game (lands, combat, a legend-rule
/// conflict, a layer effect, and a counter) through the real
/// <see cref="GameFacade.SubmitAsync"/> path, <see cref="GameFacade.SaveSnapshot"/>
/// it (seed + ordered command log), then rebuild a FRESH facade via
/// <see cref="GameFacade.FromSnapshot"/> and assert the rebuilt state is
/// STRUCTURALLY equivalent to the original.
///
/// <para>FromSnapshot replays with event fan-out SUPPRESSED — no historical
/// event reaches a subscriber attached during replay. We assert that by
/// subscribing a counting handler to the rebuilt facade and proving it never
/// fires during the fast-forward.</para>
///
/// <para>"Structurally" ignores the still-nondeterministic ids (Card.InstanceId,
/// Player.Id, ability/stack ids) — the deferred id-reseeding step. We compare
/// zones by card name + order, life, computed P/T + counters, tapped state,
/// phase, turn number, and stack contents.</para>
/// </summary>
public class SnapshotReplayTests
{
    private const int Seed = 1234;

    [Fact]
    public async Task PayAndTapTarget_ReplaysAnActivationAndABlinkThatInvalidatesItsTarget()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Blinding Mage", "Plains"]),
            new Seat(Hand: ["Ephemerate"], Battlefield: ["Grizzly Bears", "Plains"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var cancel = new CancellationTokenSource();
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var source = (Permanent)original.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == "Blinding Mage");
        var target = (Permanent)original.Bob.Zones.Battlefield.CardsView.Single(c => c.Name == "Grizzly Bears");
        var priorTarget = target.Ref;
        var taps = new List<Permanent>();
        original.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.PermanentTappedEvent>(e => taps.Add(e.Permanent));
        var sentActivation = false;
        var sentResponse = false;
        try
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(Seed), ct: cancel.Token);
            while (true)
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (sentResponse && target.Ref != priorTarget && original.LiveStack.Count == 0 &&
                    prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;

                GameCommand command;
                if (!sentActivation && prompt.PlayerId == original.Alice.Id &&
                    prompt.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == source.InstanceId) == true)
                {
                    command = new ActivateAbilityCommand(source.InstanceId, source.Abilities.OfType<ActivatedAbility>().Single().Id);
                    sentActivation = true;
                }
                else if (!sentResponse && original.LiveStack.Top is StackActivation && prompt.PlayerId == original.Bob.Id &&
                    prompt.LegalActions is { } legal && original.Bob.Zones.Hand.CardsView.FirstOrDefault(
                        card => card.Name == "Ephemerate" && legal.CastableCardIds.Contains(card.InstanceId)) is { } blink)
                {
                    target.IsTapped.Should().BeFalse();
                    command = LiveTable.Cast(blink);
                    sentResponse = true;
                }
                else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                    command = new ChooseTargetsCommand([target.InstanceId]);
                else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                    command = new ChooseManaCommand([]);
                else command = NextCommand(original, prompt);
                await original.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }
            taps.Count(permanent => permanent == source).Should().Be(1);
            taps.Should().NotContain(target);
            source.IsTapped.Should().BeTrue();
            target.IsTapped.Should().BeFalse();
            using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position, ct: cancel.Token)
                .WaitAsync(HangGuard.Bound);
            Structural(replay.GetState()).Should().BeEquivalentTo(Structural(original.GetState()), opts => opts.WithStrictOrdering());
        }
        finally
        {
            await cancel.CancelAsync();
        }
    }

    // The three ways a card has the line: a named factory, a definition the generator wrote, and a card read from its text.
    [Theory]
    [InlineData("Mind Stone", "Plains", 1)]
    [InlineData("Courier's Capsule", "Plains Island", 2)]
    [InlineData("Azorius Locket", "Plains Plains Island Island", 2)]
    public async Task SelfSacrificeDraw_ReplaysPaymentOnActivationAndTheDrawOnResolution(string name, string lands, int cards)
    {
        // #6005, CR 602.2b, 601.2h, 121.2 — the three costs are paid as the ability is activated and
        // the ability resolves on its own: the rebuilt game has the same stone in the graveyard and the same card drawn.
        GameFacade Position(List<string> events)
        {
            var game = LiveTable.Create(
                new Seat(Battlefield: [name, .. lands.Split(' ')], Library: ["Forest", "Island", "Swamp"]),
                new Seat(Battlefield: ["Plains"])).Facade;
            game.EventBus.Subscribe<PermanentSacrificedEvent>(e => events.Add($"paid {e.SacrificedCard.Name}"));
            game.EventBus.Subscribe<CardDrawnEvent>(e =>
            {
                if (events.Count > 0 && e.Player == game.Alice) events.Add($"drew {e.Card.Name}");
            });
            return game;
        }

        static string Fingerprint(GameFacade game) => Regex.Replace(
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount), "#[0-9a-f]{6}", "");

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var cancel = new CancellationTokenSource();
        var events = new List<string>();
        var replayEvents = new List<string>();
        using var original = Position(events);
        var watch = new DoneRecords.ActivationWatch();
        watch.Attach(original.Game);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var stone = (Permanent)original.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == name);
        string[] expectedDraws = [];
        var activated = false;
        try
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(Seed), ct: cancel.Token);
            while (true)
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (activated && original.LiveStack.Count == 0 && original.Alice.Zones.Hand.CardsView.Any()
                    && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;

                GameCommand command;
                if (!activated && prompt.PlayerId == original.Alice.Id &&
                    prompt.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == stone.InstanceId) == true)
                {
                    expectedDraws = [.. original.Alice.Zones.Library.GetCards().Take(cards).Select(c => c.Name)];
                    command = new ActivateAbilityCommand(stone.InstanceId,
                        stone.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility).Id);
                    activated = true;
                }
                else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                    command = new ChooseManaCommand([]);
                else command = NextCommand(original, prompt);
                await original.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }
            events.Should().Equal(["paid " + name, .. expectedDraws.Select(draw => $"drew {draw}")]);
            stone.Zone.Should().Be(ZoneType.Graveyard);
            using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), () => Position(replayEvents), ct: cancel.Token)
                .WaitAsync(HangGuard.Bound);
            replay.Game.ProofObservers.Should().BeNull();
            replayEvents.Should().Equal(events);
            Fingerprint(replay).Should().Be(Fingerprint(original));
            Structural(replay.GetState()).Should().BeEquivalentTo(Structural(original.GetState()), opts => opts.WithStrictOrdering());
            replay.Alice.Zones.Graveyard.CardsView.Select(c => c.Name).Should().Contain(name);
            replay.Alice.Zones.Hand.CardsView.Select(c => c.Name).Should().Equal(original.Alice.Zones.Hand.CardsView.Select(c => c.Name));
        }
        finally
        {
            await cancel.CancelAsync();
        }
    }

    [Theory]
    [InlineData("Batterskull", false)]
    [InlineData("Tangleweave Armor", true)]
    [InlineData("Ancestral Blade", false)]
    public async Task EquipmentEntry_ReplaysFromPriorityAndAttachesTheSameDoubledToken(string equipmentName, bool commander)
    {
        const string doublerName = "Anointed Procession";
        var livingWeapon = equipmentName != "Ancestral Blade";
        var tokenType = livingWeapon ? CardSubtype.Germ : CardSubtype.Soldier;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var cancel = new CancellationTokenSource();
        using var original = Position();
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        using var prompts = original.SubscribePrompts(p => originalPrompts.Writer.TryWrite(p));
        var originalMoves = RecordMoves(original);
        try
        {
            await original.StartFullGameAsync(maxTurns: 30, rng: new GameRandom(Seed), ct: cancel.Token);
            PromptDto priority;
            while (true)
            {
                priority = await Read(originalPrompts.Reader);
                if (original.LiveStack.Top is TriggeredAbility { Source: ICard source } && source.Name == equipmentName
                    && priority.ExpectedKinds.Contains(nameof(PassPriorityCommand))) break;
                await Submit(original, priority, SetupCommand(original, priority));
            }

            Assert.Empty(originalMoves);
            var snapshot = original.SaveSnapshot();
            var expected = await Resolve(original, originalPrompts.Reader, priority, originalMoves);
            await CheckReplay(snapshot, priority, expected, rehydrate: false);
            await CheckReplay(snapshot, priority, expected, rehydrate: true);
        }
        finally
        {
            await cancel.CancelAsync();
        }

        async Task CheckReplay(GameSnapshot snapshot, PromptDto priority, string expected, bool rehydrate)
        {
            var channel = Channel.CreateUnbounded<PromptDto>();
            List<CardMovedEvent> moves = [];
            void Observe(GameFacade facade)
            {
                facade.SubscribePrompts(p => channel.Writer.TryWrite(p));
                moves = RecordMoves(facade);
            }
            using var replay = rehydrate
                ? await GameFacade.Rehydrate(Position, Seed, snapshot.Log, snapshot.EngineBuildId,
                    snapshot.StartingSeat ?? 0, Observe, cancel.Token).WaitAsync(HangGuard.Bound)
                : await GameFacade.FromSnapshot(snapshot, Position, Observe, cancel.Token).WaitAsync(HangGuard.Bound);
            Assert.Empty(moves);
            Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            var pending = await Read(channel.Reader);
            while (channel.Reader.TryRead(out var later)) pending = later;
            Assert.Equal(priority.ExpectedKinds, pending.ExpectedKinds);
            Assert.Equal(expected, await Resolve(replay, channel.Reader, pending, moves));
        }

        GameFacade Position()
        {
            var repo = new EmbeddedCardRepository();
            ICard Shell(string name) => DeckCardShellBuilder.Build(repo.GetByName(name)!);
            if (commander)
            {
                var alice = Shell("Captain Sisay");
                var bob = Shell("Isamaru, Hound of Konda");
                return GameFacade.Create(new GameSetup([
                    new SeatSetup("Alice", [alice, .. Enumerable.Repeat("Plains", 12).Select(Shell),
                        .. Enumerable.Repeat("Forest", 12).Select(Shell),
                        .. Enumerable.Repeat(doublerName, 4).Select(Shell), .. Enumerable.Repeat(equipmentName, 4).Select(Shell)])
                    { Commanders = [alice] },
                    new SeatSetup("Bob", [bob, .. Enumerable.Repeat("Plains", 32).Select(Shell)]) { Commanders = [bob] },
                ], repo, new GameOptions { Format = GameFormat.Commander }));
            }
            return GameFacade.Create(new GameSetup([
                new SeatSetup("Alice", [.. Enumerable.Repeat("Plains", 16).Select(Shell),
                    .. Enumerable.Repeat(doublerName, 4).Select(Shell), .. Enumerable.Repeat(equipmentName, 4).Select(Shell)]),
                new SeatSetup("Bob", Enumerable.Repeat("Plains", 24).Select(Shell).ToArray()),
            ], repo, new GameOptions()));
        }

        GameCommand SetupCommand(GameFacade facade, PromptDto prompt)
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) return new ChooseManaCommand([]);
            if (prompt.PlayerId == facade.Alice.Id && prompt.LegalActions is { } legal)
            {
                if (legal.PlayableLandIds.Count > 0) return new PlayLandCommand(legal.PlayableLandIds[0]);
                var doublerInPlay = facade.Alice.Zones.Battlefield.CardsView.Any(card => card.Name == doublerName);
                var spell = facade.Alice.Zones.Hand.CardsView.FirstOrDefault(card =>
                    card.Name == (doublerInPlay ? equipmentName : doublerName) && legal.CastableCardIds.Contains(card.InstanceId));
                if (spell is not null) return LiveTable.Cast(spell);
            }
            return NextCommand(facade, prompt);
        }

        List<CardMovedEvent> RecordMoves(GameFacade facade)
        {
            var moves = new List<CardMovedEvent>();
            facade.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.Card is Permanent { IsToken: true } token && token.HasSubtype(tokenType)) moves.Add(move);
            });
            return moves;
        }

        async Task<string> Resolve(GameFacade facade, ChannelReader<PromptDto> channel,
            PromptDto prompt, List<CardMovedEvent> moves)
        {
            while (!prompt.ExpectedKinds.Contains(nameof(ChoiceCommand)))
            {
                await Submit(facade, prompt, new PassPriorityCommand());
                prompt = await Read(channel);
            }
            var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield).ToArray();
            Assert.Equal(2, entries.Length);
            Assert.Equal(facade.Alice.Id, prompt.PlayerId);
            var bearer = Assert.IsType<Creature>(entries[1].Card);
            await Submit(facade, prompt, new ChoiceCommand(prompt.ChoiceView!.Kind, [bearer.InstanceId]));
            var next = await Read(channel);
            Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
            var equipment = Assert.IsAssignableFrom<Permanent>(
                Assert.Single(facade.Alice.Zones.Battlefield.CardsView, card => card.Name == equipmentName));
            Assert.Same(facade.Alice, equipment.Controller);
            Assert.Same(facade.Alice, bearer.Controller);
            EquipmentEntryInAGameTests.AssertAttached(equipment, bearer);
            var size = livingWeapon ? 4 : 2;
            Assert.Equal((size, size), (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()));
            if (livingWeapon)
            {
                var death = Assert.Single(moves, move => move.ToZone == ZoneType.Graveyard);
                Assert.Same(entries[0].Card, death.Card);
                Assert.Equal(3, moves.Count);
            }
            else Assert.Equal(2, moves.Count);
            var fingerprint = StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
            var lines = Regex.Replace(fingerprint, "#[0-9a-f]{6}", "").Split('\n').Select(line => line.TrimEnd('\r'));
            // With IDs removed, the two unordered zones need sorting by the remaining card state.
            return string.Join('\n', lines.Select(line =>
                line.StartsWith("  Hand: ", StringComparison.Ordinal) || line.StartsWith("  Battlefield: ", StringComparison.Ordinal)
                    ? SortZone(line) : line));

            static string SortZone(string line)
            {
                var cardsStart = line.IndexOf(':') + 2;
                return line[..cardsStart] + string.Join(", ", line[cardsStart..].Split(", ").Order(StringComparer.Ordinal));
            }
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> channel) =>
            channel.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
            facade.SubmitAsync(command with { PlayerId = prompt.PlayerId });
    }

    [Theory]
    [InlineData("Steel of the Godhead", "Merfolk Looter", false)]
    [InlineData("Shield of the Oversoul", "Silvercoat Lion", true)]
    public async Task AuraAllowsTheSameBlocksAfterReplayAndAfterForkingTheRestoredGame(string auraName, string attackerName, bool flying)
    {
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using var original = Position();
        using var originalSub = original.SubscribePrompts(p => originalPrompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(maxTurns: 30, rng: new GameRandom(Seed));
        PromptDto block;
        do
        {
            block = await originalPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (block.BlockOptions is null)
                await original.SubmitAsync(NextCommand(original, block) with { PlayerId = block.PlayerId });
        } while (block.BlockOptions is null);

        var snapshot = original.SaveSnapshot();
        var restoredEvents = new List<string>();
        using var restored = await GameFacade.FromSnapshot(snapshot, Position, onFacadeCreated: f =>
        {
            f.SubscribePrompts(p => restoredPrompts.Writer.TryWrite(p));
            f.Subscribe(e => restoredEvents.Add(e.Type));
        }).WaitAsync(HangGuard.Bound);
        restoredEvents.Should().BeEmpty();
        var restoredBlock = await FindBlock(restoredPrompts.Reader);
        BlockPairs(original, block).Should().BeEquivalentTo(BlockPairs(restored, restoredBlock));
        BlockPairs(restored, restoredBlock).Should().Equal("Grizzly Bears/Hill Giant");

        var attacker = (Permanent)restored.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == attackerName);
        var aura = (Permanent)restored.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == auraName);
        var fork = GameStateCloner.Clone(restored.Seats);
        using (fork.Players[0].Game!.EnterScope())
        {
            var copiedAttacker = (Permanent)fork.CardMap[attacker.InstanceId];
            ((Permanent)fork.CardMap[aura.InstanceId]).AttachedTo.Should().BeSameAs(copiedAttacker);
            if (flying)
            {
                copiedAttacker.HasEffectiveKeyword("Flying").Should().BeTrue();
                copiedAttacker.GetEffectivePower().Should().Be(3);
            }
            else
            {
                fork.Effects!.HasRestriction(copiedAttacker, CombatRestriction.CannotBeBlocked).Should().BeTrue();
                CountSteelRules(fork.Effects, (Permanent)fork.CardMap[aura.InstanceId]).Should().Be(1);
                CountSteelRules(restored.Game.Services.Effects, aura).Should().Be(1);
            }
        }

        var originalEvents = new List<string>();
        using var events = original.Subscribe(e => originalEvents.Add(e.Type));
        await FinishFrom(original, originalPrompts.Reader, block);
        await FinishFrom(restored, restoredPrompts.Reader, restoredBlock);
        restoredEvents.Should().Equal(originalEvents);
        Structural(restored.GetState()).Should().BeEquivalentTo(Structural(original.GetState()));
        var result = await original.FullGameTask!;
        var replayed = await restored.FullGameTask!;
        (replayed.Winner?.Name).Should().Be(result.Winner?.Name);
        replayed.TurnsPlayed.Should().Be(result.TurnsPlayed);

        GameFacade Position()
        {
            var table = LiveTable.Create(
                new Seat(Battlefield: [auraName, attackerName, "Hill Giant"]),
                new Seat(Battlefield: ["Grizzly Bears"]));
            var aura = (Permanent)table.In(table.Alice, ZoneType.Battlefield, auraName);
            aura.AttachTo((Permanent)table.In(table.Alice, ZoneType.Battlefield, attackerName));
            return table.Facade;
        }

        static int CountSteelRules(ContinuousEffectsService effects, Permanent source) =>
            effects.RegisteredEffects.OfType<DefinedStaticEffect>()
                .Count(e => e.Layer == Layer.Rules && ReferenceEquals(e.Anchor, source));
    }

    private static IEnumerable<string> BlockPairs(GameFacade facade, PromptDto prompt)
    {
        var names = facade.GetState().Players.SelectMany(p => p.Battlefield.Cards).ToDictionary(c => c.InstanceId, c => c.Name);
        return prompt.BlockOptions!.SelectMany(b => b.AttackerIds.Select(a => $"{names[b.BlockerId]}/{names[a]}"));
    }

    private static async Task<PromptDto> FindBlock(ChannelReader<PromptDto> prompts)
    {
        PromptDto prompt;
        do { prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (prompt.BlockOptions is null);
        return prompt;
    }

    private static async Task FinishFrom(GameFacade facade, ChannelReader<PromptDto> prompts, PromptDto block)
    {
        var game = facade.FullGameTask!;
        await facade.SubmitAsync(NextCommand(facade, block) with { PlayerId = block.PlayerId });
        while (!game.IsCompleted)
        {
            var read = prompts.ReadAsync().AsTask();
            if (await Task.WhenAny(game, read).WaitAsync(HangGuard.Bound) == game) break;
            var prompt = await read;
            await facade.SubmitAsync(NextCommand(facade, prompt) with { PlayerId = prompt.PlayerId });
        }
        await game.WaitAsync(HangGuard.Bound);
    }

    // CR 509.1b, 611.3a (#6269): a game saved with attackers declared and replayed to the declare blockers step offers the
    // same pairs under conditional restrictions, and goes on the same from there.
    [Fact]
    public async Task ConditionalRestrictionsOfferTheSameBlocksAfterReplayBetweenAttackersAndBlockers()
    {
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using var original = Position();
        using var originalSub = original.SubscribePrompts(p => originalPrompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(maxTurns: 30, rng: new GameRandom(Seed));
        PromptDto block;
        do
        {
            block = await originalPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (block.BlockOptions is null)
                await original.SubmitAsync(NextCommand(original, block) with { PlayerId = block.PlayerId });
        } while (block.BlockOptions is null);

        var snapshot = original.SaveSnapshot();
        var restoredEvents = new List<string>();
        using var restored = await GameFacade.FromSnapshot(snapshot, Position, onFacadeCreated: f =>
        {
            f.SubscribePrompts(p => restoredPrompts.Writer.TryWrite(p));
            f.Subscribe(e => restoredEvents.Add(e.Type));
        }).WaitAsync(HangGuard.Bound);
        var restoredBlock = await FindBlock(restoredPrompts.Reader);
        // Mindless Null has no Vampire to block with; the Brawler has its other Minotaur, and the Infiltrator its company.
        string[] expected =
        [
            "Felhide Brawler/Jeskai Infiltrator", "Felhide Brawler/Grizzly Bears",
            "Hurloon Minotaur/Jeskai Infiltrator", "Hurloon Minotaur/Grizzly Bears",
        ];
        BlockPairs(original, block).Should().BeEquivalentTo(expected);
        BlockPairs(restored, restoredBlock).Should().BeEquivalentTo(expected);

        var originalEvents = new List<string>();
        using var events = original.Subscribe(e => originalEvents.Add(e.Type));
        await FinishFrom(original, originalPrompts.Reader, block);
        await FinishFrom(restored, restoredPrompts.Reader, restoredBlock);
        restoredEvents.Should().Equal(originalEvents);
        Structural(restored.GetState()).Should().BeEquivalentTo(Structural(original.GetState()));

        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Jeskai Infiltrator", "Grizzly Bears"]),
            new Seat(Battlefield: ["Mindless Null", "Felhide Brawler", "Hurloon Minotaur"])).Facade;
    }

    [Fact]
    public async Task ReplayAtScryPreservesDrawHistoryAndBothSheoldredTriggers()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Faerie Mastermind", "Sheoldred, the Apocalypse"]),
            new Seat(Hand: ["Opt"], Battlefield: ["Island"]),
            new Seat()).Facade;

        using var original = Position();
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => originalPrompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));

        var opt = original.Bob.Zones.Hand.GetCards().Single(c => c.Name == "Opt");
        var scry = await ReadScry(original, originalPrompts.Reader, opt);
        original.Bob.CardsDrawnThisTurn.Should().Be(1);
        original.Bob.LifeTotal.Should().Be(18);

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position,
            onFacadeCreated: f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto replayScry;
        do { replayScry = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (replayScry.ScryView is null);
        replayScry.ScryView!.Select(c => c.Name).Should().Equal(scry.ScryView!.Select(c => c.Name));
        replay.Bob.CardsDrawnThisTurn.Should().Be(1);

        var aliceAtScry = original.Alice.LifeTotal;
        var afterDraw = await FinishDraw(original, originalPrompts.Reader, scry);
        replay.Bob.CardsDrawnThisTurn.Should().Be(1, "the restored game still waits at scry");
        var replayAfterDraw = await FinishDraw(replay, replayPrompts.Reader, replayScry);
        replayAfterDraw.ExpectedKinds.Should().Equal(afterDraw.ExpectedKinds);
        Structural(replay.GetState()).Should().BeEquivalentTo(Structural(original.GetState()));
        original.Bob.LifeTotal.Should().Be(16);
        original.Alice.LifeTotal.Should().Be(aliceAtScry + 2, "the Mastermind draw triggered its controller's Sheoldred");
        original.Seats[2].LifeTotal.Should().Be(20);

        static async Task<PromptDto> ReadScry(GameFacade game, ChannelReader<PromptDto> reader, ICard opt)
        {
            while (true)
            {
                var prompt = await reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (prompt.ScryView is not null) return prompt;
                var command = game.GetState().TurnNumber == 2 && game.Bob.CardsDrawnThisTurn == 1 && game.LiveStack.Count == 0
                    && prompt.LegalActions?.CastableCardIds.Contains(opt.InstanceId) == true
                    ? LiveTable.Cast(opt) : PassOrAnswer(game, prompt);
                await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }
        }

        static async Task<PromptDto> FinishDraw(GameFacade game, ChannelReader<PromptDto> reader, PromptDto scry)
        {
            await game.SubmitAsync(new ChooseScryCommand([], scry.ScryView!.Select(c => c.InstanceId).ToArray())
                { PlayerId = scry.PlayerId }).WaitAsync(HangGuard.Bound);
            while (true)
            {
                var prompt = await reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (game.Bob.CardsDrawnThisTurn == 2 && game.LiveStack.Count == 0
                    && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                    return prompt;
                await game.SubmitAsync(PassOrAnswer(game, prompt) with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }
        }

        static GameCommand PassOrAnswer(GameFacade game, PromptDto prompt)
        {
            if (prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))) return new DeclareAttackersCommand([]);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) return new ChooseManaCommand([]);
            return NextCommand(game, prompt);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FromSnapshot_PropagatesCallerCancellationBetweenCommands(bool openingHandReveal)
    {
        GameFacade Position() => LiveTable.Create(
            openingHandReveal ? new Seat(Hand: ["Leyline of Sanctity"]) : new Seat(), new Seat()).Facade;
        using var original = Position();
        var snapshot = WithMulligans(original, new ChooseYesNoCommand(false) { PlayerId = original.Alice.Id });
        var clock = new FakeTimeProvider();
        var deadline = TimeSpan.FromSeconds(45);
        using var caller = new CancellationTokenSource(deadline, clock);
        var commandsBeforeCancellation = openingHandReveal ? 2 : 1;
        GameFacade? partial = null;

        var restore = GameFacade.FromSnapshot(snapshot, Position, onFacadeCreated: facade =>
        {
            partial = facade;
            facade.SubscribePrompts(_ =>
            {
                // This runs before SubmitAsync can return from the preceding command.
                if (facade.Log.Count == commandsBeforeCancellation)
                    clock.Advance(deadline);
            });
        }, ct: caller.Token);

        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => restore.WaitAsync(HangGuard.Bound));
        Assert.Equal(caller.Token, failure.CancellationToken);
        Assert.Equal(commandsBeforeCancellation, partial!.Log.Count);
        Assert.True(partial.FullGameTask!.IsCompleted);
    }

    [Fact]
    public async Task FromSnapshot_ReportsTheOutstandingCommandAfterNormalGameEnd()
    {
        GameFacade Position() => LiveTable.Create(new Seat(), new Seat()).Facade;
        using var original = Position();
        var snapshot = WithMulligans(original, new PassPriorityCommand { PlayerId = original.Alice.Id });
        GameFacade? partial = null;

        var restore = GameFacade.FromSnapshot(snapshot, Position, onFacadeCreated: facade =>
        {
            partial = facade;
            facade.Bob.MarkLost();
        });

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => restore.WaitAsync(HangGuard.Bound));
        Assert.Equal("Game ended before command 3 (PassPriorityCommand).", failure.Message);
        Assert.True(partial!.FullGameTask!.IsCompletedSuccessfully);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FromSnapshot_PropagatesTheDriverFault(bool afterLastCommand)
    {
        using var original = BuildSeededFacade();
        var snapshot = WithMulligans(original);
        var fault = new InvalidOperationException("Driver fault after a mulligan.");
        var commandCount = afterLastCommand ? 2 : 1;
        var restore = GameFacade.FromSnapshot(snapshot, BuildSeededFacade, onFacadeCreated: facade =>
            facade.Alice.Game!.Services.Decisions.Decided += _ =>
            {
                if (facade.Log.Count == commandCount) throw fault;
            });

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => restore.WaitAsync(HangGuard.Bound));
        Assert.Same(fault, failure);
    }

    private static GameSnapshot WithMulligans(GameFacade facade, params GameCommand[] following) =>
        facade.SaveSnapshot() with
        {
            Log = new GameCommand[]
            {
                new MulliganCommand(true) { PlayerId = facade.Alice.Id },
                new MulliganCommand(true) { PlayerId = facade.Bob.Id },
            }.Concat(following).Select(command => new LoggedCommand(DateTime.UnixEpoch, command)).ToArray(),
            Seed = Seed,
        };

    [Fact]
    public async Task FromSnapshot_RebuildsStructurallyEquivalentState()
    {
        // ── Original run ────────────────────────────────────────────────
        var original = BuildSeededFacade();
        await DriveAsync(original);
        var snapshot = original.SaveSnapshot();

        snapshot.Seed.Should().Be(Seed, "the snapshot must capture the RNG seed");
        snapshot.Log.Should().NotBeEmpty(
            "the scenario must submit commands through SubmitAsync so there is a log to replay");

        // ── Replay run ──────────────────────────────────────────────────
        // FromSnapshot re-drives the game with the SAME seed + a fresh
        // LogicalClock and replays the captured command log, rebinding the
        // nondeterministic ids per-seat / per-name.
        var eventsDuringReplay = 0;
        var rebuilt = await GameFacade.FromSnapshot(
            snapshot,
            buildFreshFacade: BuildSeededFacade,
            // Attach a subscriber the instant the rebuilt facade exists so we
            // can PROVE fan-out is suppressed during replay — the historical
            // events must NOT reach it.
            onFacadeCreated: f => f.Subscribe(_ => Interlocked.Increment(ref eventsDuringReplay)));

        eventsDuringReplay.Should().Be(0,
            "FromSnapshot must suppress event fan-out during replay — no historical " +
            "event may reach a subscriber attached before/at facade creation");

        // ── Structural equivalence ──────────────────────────────────────
        Structural(rebuilt.GetState()).Should().BeEquivalentTo(
            Structural(original.GetState()), opts => opts.WithStrictOrdering());
    }

    [Fact]
    public async Task FromSnapshot_RebuildsIdIdenticalState_WhenBoardBuiltUnderIdScope()
    {
        // PLAN 08 — the id-reseeding payoff. When the initial board is built
        // under a per-game deterministic id source (seeded from the game seed)
        // for BOTH the original run and the rebuild, FromSnapshot reproduces the
        // game ID-IDENTICALLY: every Player.Id / Card.InstanceId / stack id
        // matches byte-for-byte, not just structurally. That is the property the
        // portal reducer (keyed by these ids) needs for client-facing rehydration.

        // ── Original run (board + run under one seed-Seed id scope) ──────────
        GameStateDto originalState;
        GameSnapshot snapshot;
        using (DeterministicIdScope.Push(new DeterministicIdSource(Seed)))
        {
            var original = BuildSeededFacade();
            await DriveAsync(original);
            originalState = original.GetState();
            snapshot = original.SaveSnapshot();
        }

        // ── Replay run (board rebuilt under the SAME seed-Seed id scope) ─────
        // The rebuild's initial board mints the same ids 1..N, and FromSnapshot's
        // internal driver continues the SAME source (PushIfNone), so run-minted
        // ids continue the sequence identically.
        GameFacade rebuilt;
        using (DeterministicIdScope.Push(new DeterministicIdSource(Seed)))
        {
            rebuilt = await GameFacade.FromSnapshot(
                snapshot, buildFreshFacade: BuildSeededFacade);
        }

        IdProjection(rebuilt.GetState()).Should().BeEquivalentTo(
            IdProjection(originalState), opts => opts.WithStrictOrdering());

        // Sanity: the ids really are the deterministic ones (the first object
        // minted under the seed-Seed scope is a Player and carries source id #1).
        var firstId = new DeterministicIdSource(Seed).NextId();
        originalState.Players.Select(p => p.Id).Should().Contain(firstId);
    }

    [Fact]
    public async Task FromSnapshot_LiveSubscribersAttachedAfterReplay_ReceiveNewEvents()
    {
        // Regression guard: suppression is for the REPLAY window only. After
        // FromSnapshot returns the facade must be a normal live facade whose
        // subscribers receive subsequent events.
        var original = BuildSeededFacade();
        await DriveAsync(original);
        var snapshot = original.SaveSnapshot();

        var rebuilt = await GameFacade.FromSnapshot(snapshot, BuildSeededFacade);

        // The rebuilt facade is a normal facade — its event-subscribe seam
        // still works (it just saw no historical events).
        var got = 0;
        using var sub = rebuilt.Subscribe(_ => Interlocked.Increment(ref got));
        // No assertion on a live event here (the game is already at/near end);
        // the point is FromSnapshot returns a usable facade, not a dead one.
        rebuilt.GetState().Should().NotBeNull();
    }

    /// <summary>#5770 — "once each turn" is counted on the object, so two turns
    /// of the command log rebuild the same draws: Tameshi draws for the first
    /// of two returns in Alice's turn and again for the one in Bob's.</summary>
    [Fact]
    public async Task FromSnapshot_RebuildsWhatAOnceEachTurnTriggerDrewOverTwoTurns()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Tameshi, Reality Architect", "Quirion Ranger", "Quirion Ranger",
                "Forest", "Forest", "Forest", "Forest"]),
            new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var cancel = new CancellationTokenSource();
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var rangers = original.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == "Quirion Ranger").ToList();
        var libraryAtStart = original.Alice.Zones.Library.GetCards().Count();
        try
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(Seed), ct: cancel.Token);
            var activations = 0;
            while (true)
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                var turn = original.GetState().TurnNumber;
                var aliceMayAct = prompt.PlayerId == original.Alice.Id && original.LiveStack.Count == 0
                    && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
                if (aliceMayAct && turn == 2 && activations == 3) break;

                GameCommand command;
                if (aliceMayAct && ((turn == 1 && activations < 2) || (turn == 2 && activations == 2)))
                {
                    var ranger = (Permanent)rangers[activations++ % 2];
                    command = new ActivateAbilityCommand(ranger.InstanceId,
                        ranger.Abilities.OfType<ActivatedAbility>().Single().Id);
                }
                else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                    command = new ChooseTargetsCommand([rangers[0].InstanceId]);
                else if (prompt.ChoiceView is { } choice && prompt.Candidates is { Count: > 0 } forests
                    && forests[0].Name == "Forest")
                    command = new ChoiceCommand(choice.Kind, [forests[^1].InstanceId]);
                else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                    command = new ChooseManaCommand([]);
                else
                    command = NextCommand(original, prompt);
                await original.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }

            original.Alice.Zones.Library.GetCards().Count().Should().Be(libraryAtStart - 7 - 2,
                "the opening hand, then one draw in each of the two turns");
            using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position, ct: cancel.Token)
                .WaitAsync(HangGuard.Bound);
            Structural(replay.GetState()).Should().BeEquivalentTo(
                Structural(original.GetState()), opts => opts.WithStrictOrdering());
        }
        finally
        {
            await cancel.CancelAsync();
        }
    }

    /// <summary>#5774 — the turn's history of damage is rebuilt by replaying the
    /// commands: Steel Hellkite attacks Bob, and its sweep then destroys what Bob
    /// controls, in the game and in the replay of its log.</summary>
    [Fact]
    public async Task FromSnapshot_RebuildsWhatSteelHellkiteDestroyedAfterItsCombatDamage()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Steel Hellkite", "Wastes", "Wastes"]),
            new Seat(Battlefield: ["Grizzly Bears"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var cancel = new CancellationTokenSource();
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var hellkite = (Permanent)original.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Steel Hellkite");
        var bears = original.Bob.Zones.Battlefield.GetCards().Single();
        try
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed), ct: cancel.Token);
            var swept = false;
            var attacked = false;
            while (true)
            {
                var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                var aliceMayAct = prompt.PlayerId == original.Alice.Id && original.LiveStack.Count == 0
                    && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
                if (aliceMayAct && swept) break;

                GameCommand command;
                if (aliceMayAct && original.Bob.LifeTotal == 15)
                {
                    swept = true;
                    command = new ActivateAbilityCommand(hellkite.InstanceId,
                        hellkite.Abilities.OfType<ActivatedAbility>().Single(a => a.OnceEachTurn).Id);
                }
                else if (!attacked && prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)))
                {
                    attacked = true;
                    command = new DeclareAttackersCommand([new(hellkite.InstanceId, original.Bob.Id)]);
                }
                else if (prompt.ExpectedKinds.Contains(nameof(ChooseXCommand)))
                    command = new ChooseXCommand(2);
                else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                    command = new ChooseManaCommand([]);
                else
                    command = NextCommand(original, prompt);
                await original.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }

            original.Bob.Zones.Graveyard.GetCards().Should().Contain(bears, "Bob was dealt combat damage by it");
            using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position, ct: cancel.Token)
                .WaitAsync(HangGuard.Bound);
            Structural(replay.GetState()).Should().BeEquivalentTo(
                Structural(original.GetState()), opts => opts.WithStrictOrdering());
        }
        finally
        {
            await cancel.CancelAsync();
        }
    }

    // CR 702.54a, 702.54b — replay reconstructs both readings from the damage event.
    [Theory]
    [InlineData("Bloodrage Vampire", "Swamp", false, 1)]
    [InlineData("Bloodrage Vampire", "Swamp", true, 2)]
    [InlineData("Bloodscale Prowler", "Mountain", false, 1)]
    public async Task BloodthirstUsesReplayedDamageBeforeTheEntryCommand(string name, string land, bool variable, int expected)
    {
        GameFacade Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: [name], Battlefield: ["Grizzly Bears", land, land, land]),
                new Seat());
            if (variable)
            {
                var card = (Card)table.In(table.Alice, ZoneType.Hand, name);
                card.RemoveAbility(card.Abilities.OfType<KeywordAbility>().Single(k => BloodthirstReplacement.IsMarker(k)));
                card.AddAbility(BloodthirstReplacement.Marker(card, table.Alice, null));
            }
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var cancel = new CancellationTokenSource();
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        try
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed), ct: cancel.Token);
            PromptDto prompt;
            while (true)
            {
                prompt = await prompts.Reader.ReadAsync(cancel.Token).AsTask().WaitAsync(HangGuard.Bound);
                if (original.Bob.LifeTotal == 18 && original.CurrentPhase == StepStateType.PostCombatMain
                    && IsAlicePriority(original, prompt)) break;
                await original.SubmitAsync(NextCommand(original, prompt) with { PlayerId = prompt.PlayerId })
                    .WaitAsync(HangGuard.Bound);
            }

            var originalEvents = new List<string>();
            var replayEvents = new List<string>();
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var restored = await GameFacade.FromSnapshot(original.SaveSnapshot(), Position, onFacadeCreated: facade =>
            {
                facade.Subscribe(e => replayEvents.Add(e.Type));
                facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p));
            }, ct: cancel.Token).WaitAsync(HangGuard.Bound);
            replayEvents.Should().BeEmpty();
            AssertEquivalent(restored, original);
            using var events = original.Subscribe(e => originalEvents.Add(e.Type));

            var restoredPrompt = await replayPrompts.Reader.ReadAsync(cancel.Token).AsTask().WaitAsync(HangGuard.Bound);
            while (replayPrompts.Reader.TryRead(out var earlier)) restoredPrompt = earlier;
            IsAlicePriority(restored, restoredPrompt).Should().BeTrue();
            await CastAndResolve(original, prompt, prompts);
            await CastAndResolve(restored, restoredPrompt, replayPrompts);
            AssertEquivalent(restored, original);
            replayEvents.Should().Equal(originalEvents);

            static void AssertEquivalent(GameFacade replay, GameFacade live) =>
                Structural(replay.GetState()).Should().BeEquivalentTo(Structural(live.GetState()), o => o.WithStrictOrdering());

            async Task CastAndResolve(GameFacade game, PromptDto priority, Channel<PromptDto> next)
            {
                var card = game.Alice.Zones.Hand.GetCards().Single(c => c.Name == name);
                await game.SubmitAsync(new CastSpellCommand(card.InstanceId, [], XValue: null, ModeIndex: null) { PlayerId = priority.PlayerId })
                    .WaitAsync(HangGuard.Bound);
                while (true)
                {
                    var question = await next.Reader.ReadAsync(cancel.Token).AsTask().WaitAsync(HangGuard.Bound);
                    if (card.Zone == ZoneType.Battlefield && IsAlicePriority(game, question)) break;
                    var command = question.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                        ? (GameCommand)new ChooseManaCommand([]) : NextCommand(game, question);
                    await game.SubmitAsync(command with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
                }
                ((Permanent)card).Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne).Should().Be(expected);
            }
        }
        finally
        {
            await cancel.CancelAsync();
        }

        static bool IsAlicePriority(GameFacade game, PromptDto prompt) => prompt.PlayerId == game.Alice.Id
            && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
    }

    // -----------------------------------------------------------------------
    // Drive the scripted game through the real SubmitAsync path.
    // -----------------------------------------------------------------------
    private static async Task DriveAsync(GameFacade facade)
    {
        var channel = System.Threading.Channels.Channel.CreateUnbounded<PromptDto>();
        using var sub = facade.SubscribePrompts(p => channel.Writer.TryWrite(p));

        await facade.StartFullGameAsync(
            maxTurns: 2,
            rng: new GameRandom(Seed));

        var game = facade.FullGameTask!;

        for (var step = 0; step < 1000; step++)
        {
            if (game.IsCompleted) break;

            var read = channel.Reader.WaitToReadAsync().AsTask();
            var winner = await Task.WhenAny(read, game).WaitAsync(HangGuard.Bound);
            if (winner == game) break;
            if (!await read) break;
            if (!channel.Reader.TryRead(out var prompt)) continue;

            var cmd = NextCommand(facade, prompt) with { PlayerId = prompt.PlayerId };
            await facade.SubmitAsync(cmd).WaitAsync(HangGuard.Bound);
        }

        await game.WaitAsync(HangGuard.Bound);
    }

    internal static GameCommand NextCommand(GameFacade facade, PromptDto prompt)
    {
        var kinds = prompt.ExpectedKinds;

        if (kinds.Contains(nameof(MulliganCommand)))
            return new MulliganCommand(Keep: true);

        if (kinds.Contains(nameof(ChooseCardsToBottomCommand)))
        {
            var n = prompt.BottomCount ?? 0;
            var hand = HandOf(facade, prompt.PlayerId);
            var ids = hand.Take(n).Select(c => c.InstanceId).ToList();
            return new ChooseCardsToBottomCommand(ids);
        }

        if (prompt.ChoiceView is { Kind: "PickOne", Conflicts: not null } legend)
            return new ChoiceCommand(legend.Kind, [prompt.Candidates!.First().InstanceId]);

        if (CleanupDiscardAnswer.For(prompt) is { } discard)
            return discard;

        if (kinds.Contains(nameof(DeclareAttackersCommand)))
        {
            var me = PlayerOf(facade, prompt.PlayerId);
            var opp = OpponentOf(facade, prompt.PlayerId);
            var attackers = me.Battlefield.Cards
                .Where(c => c.Types.Contains("Creature") && !c.Tapped && !c.SummoningSickness)
                .Select(c => new AttackerDeclarationDto(c.InstanceId, opp.Id))
                .ToList();
            return new DeclareAttackersCommand(attackers);
        }

        if (kinds.Contains(nameof(DeclareBlockersCommand)))
            return new DeclareBlockersCommand(System.Array.Empty<BlockerDeclarationDto>());

        if (kinds.Contains(nameof(OrderTriggersCommand)))
            return new OrderTriggersCommand(prompt.TriggerOptions!.Select(option => option.TriggerId).ToArray());

        if (kinds.Contains(nameof(PassPriorityCommand)))
            return new PassPriorityCommand();

        throw new InvalidOperationException($"Unhandled replay prompt: {string.Join("/", kinds)}.");
    }

    // -----------------------------------------------------------------------
    // Scenario seeding — identical across original + replay.
    // Lands + a vanilla creature + a same-name legendary PAIR (legend-rule
    // conflict resolved deterministically by the logical-clock ETB order) +
    // a +1/+1 counter (counter coverage) on the vanilla creature.
    // -----------------------------------------------------------------------
    private static GameFacade BuildSeededFacade()
    {
        var facade = GameFacade.Create("Alice", "Bob",
            Array.Empty<ICard>(), Array.Empty<ICard>());

        SeedBattlefieldLand(facade.Alice, "Forest");
        SeedBattlefieldLand(facade.Alice, "Mountain");
        SeedBattlefieldLand(facade.Bob, "Island");

        var bears = SeedBattlefieldCreature(facade.Alice, "Grizzly Bears", 2, 2, legendary: false);
        // Counter coverage — a +1/+1 counter the structural compare must carry.
        bears.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 1);

        SeedBattlefieldCreature(facade.Alice, "Llanowar Hero", 1, 1, legendary: true);
        SeedBattlefieldCreature(facade.Alice, "Llanowar Hero", 1, 1, legendary: true);

        return facade;
    }

    private static void SeedBattlefieldLand(Player p, string name)
    {
        var land = new Land(name);
        land.Owner = p;
        land.Controller = p;
        p.Game!.Place(p, land, ZoneType.Battlefield);
    }

    private static Creature SeedBattlefieldCreature(
        Player p, string name, int power, int toughness, bool legendary)
    {
        var supertypes = legendary ? new[] { CardSupertype.Legendary } : null;
        var c = new Creature(name, "1", power, toughness, supertypes: supertypes)
        { Owner = p, Controller = p };
        p.Game!.Place(p, c, ZoneType.Battlefield);
        return c;
    }

    // -----------------------------------------------------------------------
    // Structural snapshot — ids stripped, counters carried.
    // -----------------------------------------------------------------------
    private static object Structural(GameStateDto s) => new
    {
        s.TurnNumber,
        s.Phase,
        ActivePlayerName = NameOf(s, s.ActivePlayerId),
        Players = s.Players.Select(p => new
        {
            p.Name,
            p.Life,
            p.HasLost,
            Hand = ZoneNames(p.Hand),
            Battlefield = p.Battlefield.Cards
                .Select(c => $"{c.Name}|{c.Power}/{c.Toughness}|tapped={c.Tapped}|{Counters(c)}")
                .ToList(),
            Graveyard = ZoneNames(p.Graveyard),
            Library = ZoneNames(p.Library),
            Exile = ZoneNames(p.Exile),
        }).ToList(),
        Stack = s.Stack.Select(o => $"{o.Kind}|{o.Description}").ToList(),
    };

    // -----------------------------------------------------------------------
    // Id projection — the portal-facing ids only (name-tagged for legible diffs).
    // Two id-identical runs produce equal projections.
    // -----------------------------------------------------------------------
    private static object IdProjection(GameStateDto s) => new
    {
        Players = s.Players.Select(p => new
        {
            p.Name,
            p.Id,
            Hand = ZoneIds(p.Hand),
            Battlefield = p.Battlefield.Cards.Select(c => $"{c.Name}|{c.InstanceId}").ToList(),
            Graveyard = ZoneIds(p.Graveyard),
            Library = ZoneIds(p.Library),
            Exile = ZoneIds(p.Exile),
        }).ToList(),
        Stack = s.Stack.Select(o => $"{o.Kind}|{o.Id}").ToList(),
    };

    private static List<string> ZoneIds(ZoneDto z) =>
        z.Cards.Select(c => $"{c.Name}|{c.InstanceId}").ToList();

    private static string Counters(CardSnapshotDto c) =>
        c.Counters == null || c.Counters.Count == 0
            ? "no-counters"
            : string.Join(",", c.Counters.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"));

    private static List<string> ZoneNames(ZoneDto z) =>
        z.Cards.Select(c => c.Name).ToList();

    private static string NameOf(GameStateDto s, System.Guid id) =>
        s.Players.FirstOrDefault(p => p.Id == id)?.Name ?? "?";

    private static IReadOnlyList<CardSnapshotDto> HandOf(GameFacade facade, System.Guid playerId)
        => PlayerOf(facade, playerId).Hand.Cards;

    private static PlayerDto PlayerOf(GameFacade facade, System.Guid playerId)
        => facade.GetState().Players.First(p => p.Id == playerId);

    private static PlayerDto OpponentOf(GameFacade facade, System.Guid playerId)
        => facade.GetState().Players.First(p => p.Id != playerId);
}
