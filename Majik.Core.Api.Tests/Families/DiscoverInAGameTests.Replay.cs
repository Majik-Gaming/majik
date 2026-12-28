using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscoverInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePrintedTreasureFollowUpReplaysFromItsSuspendedDiscoverChoice(bool accept)
    {
        const string hit = "Centaur Courser";
        const string source = "Hit the Mother Lode";
        const int seed = 4;
        GameFacade Create()
        {
            var library = new[] { "Forest", "Mountain", "Plains", "Island", "Swamp", "Wastes", "Forest", "Mountain",
                "Plains", "Island", "Swamp", "Wastes", "Forest", "Mountain", "Plains", "Island", hit, hit, hit };
            var table = LiveTable.Create(new Seat(Hand: [source], Battlefield: [.. Enumerable.Repeat("Mountain", 7)],
                Library: library, Wastes: 0), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Create();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        var suspended = await StartDiscover(live, livePrompts, hit, seed, source);
        var parent = Assert.IsType<Spell>(live.LiveStack.CurrentlyResolving);
        Assert.Equal(source, parent.Card.Name);
        var checkpoint = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(checkpoint, Create, facade =>
            facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await NextPrompt(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;

        Assert.Equal(parent.Id, Assert.IsType<Spell>(replay.LiveStack.CurrentlyResolving).Id);
        Assert.Equal(suspended.YesNoView, restored.YesNoView);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        var liveResult = await Finish(live, livePrompts, suspended);
        var replayResult = await Finish(replay, replayPrompts, restored);
        Assert.Equal(liveResult.State, replayResult.State);
        Assert.Equal(liveResult.Tokens, replayResult.Tokens);
        Assert.Equal(NextOrderDraw(live), NextOrderDraw(replay));

        async Task<(string State, ObjectRef[] Tokens)> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
        {
            var discovered = Assert.IsType<Creature>(game.Alice.Zones.Exile.CardsView[^1]);
            var response = await Answer(game, prompts, prompt, new ChooseYesNoCommand(accept));
            Assert.Contains(nameof(PassPriorityCommand), response.ExpectedKinds);
            Assert.Null(game.LiveStack.CurrentlyResolving);
            Assert.Equal(accept ? ZoneType.Stack : ZoneType.Hand, discovered.Zone);
            var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => card.IsToken && card.Name == PredefinedToken.Treasure.TokenName).ToArray();
            Assert.Equal(7, tokens.Length);
            Assert.All(tokens, token => Assert.True(token.IsTapped));
            return (Fingerprint(game), tokens.Select(token => token.Ref).ToArray());
        }
    }

    [Theory]
    [InlineData(Mouse, "offspring", 2, false)]
    [InlineData(Mouse, "plain", 0, false)]
    [InlineData("Wear // Tear", "Tear", 0, false)]
    [InlineData("Wear // Tear", "Tear", 0, true)]
    [InlineData("Lightning Bolt", "cancel", 0, false)]
    [InlineData("Lightning Bolt", "decline", 0, false)]
    public async Task ASuspendedDiscoverReplaysItsChoiceAndFinishesWithTheSameObjects(
        string name, string choice, int mana, bool saveBeforeFaceChoice)
    {
        const int seed = 4;
        var accept = choice is not ("cancel" or "decline");
        GameFacade Create() => Position(name, 3, choice == "plain" ? ["Mountain"] : ["Mountain", "Mountain"],
            [Anthem, "Sol Ring"], withMisses: true).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Create();
        var liveTrace = new DiscoveryTrace(live);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var pending = await StartDiscover(live, prompts, name, seed);
        if (!saveBeforeFaceChoice && choice is not ("decline" or "plain"))
            pending = await Answer(live, prompts, pending, new ChooseYesNoCommand(true));

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.CurrentlyResolving);
        var during = Fingerprint(live);
        var pendingExiles = Refs(live.Alice.Zones.Exile.CardsView);
        if (choice == "Tear")
        {
            var liveCard = live.Alice.Zones.Exile.CardsView[^1];
            var fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent(),
                liveStack: live.LiveStack);
            var forkCard = fork.State.CardMap[liveCard.InstanceId];
            Assert.Equal(((Card)liveCard).Ref, ((Card)forkCard).Ref);
            Assert.Same(SplitCards.For(liveCard), SplitCards.For(forkCard));
            using var detachedIds = DeterministicIdScope.PushOutsideAnyGame();
            Assert.NotSame(SplitCards.HalfReference(liveCard, SplitCardCast.Half.Right),
                SplitCards.HalfReference(forkCard, SplitCardCast.Half.Right));
        }
        var prefix = Refs(live.Alice.Zones.Library.CardsView);
        Assert.NotEmpty(prefix);
        Assert.True(pendingExiles.Length >= 3, "Two or more misses must consume the order stream.");
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        DiscoveryTrace? replayTrace = null;
        using var replay = await GameFacade.FromSnapshot(saved, Create, facade =>
        {
            replayTrace = new DiscoveryTrace(facade);
            facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p));
        }).WaitAsync(HangGuard.Bound);
        var restored = await NextPrompt(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;

        var restoredFiring = Assert.IsType<TriggeredAbility>(replay.LiveStack.CurrentlyResolving);
        Assert.Equal((firing.Id, firing.SourceObject), (restoredFiring.Id, restoredFiring.SourceObject));
        Assert.Equal(during, Fingerprint(replay));
        Assert.Equal(pendingExiles, Refs(replay.Alice.Zones.Exile.CardsView));
        Assert.Equal(pending.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(pending.YesNoView, restored.YesNoView);
        (restored.ModeOptions ?? []).Should().Equal(pending.ModeOptions ?? []);
        Assert.Equal(pending.Candidates?.Select(c => c.InstanceId), restored.Candidates?.Select(c => c.InstanceId));

        Assert.Equal(await Finish(live, prompts, pending, liveTrace), await Finish(replay, replayPrompts, restored, replayTrace!));
        Assert.Equal(liveTrace.Events, replayTrace!.Events);
        Assert.Equal(NextOrderDraw(live), NextOrderDraw(replay));

        async Task<string> Finish(GameFacade game, Channel<PromptDto> flow, PromptDto prompt, DiscoveryTrace trace)
        {
            var hit = Assert.IsAssignableFrom<Card>(game.Alice.Zones.Exile.CardsView[^1]);
            Assert.Equal(pendingExiles[^1], hit.Ref);
            Assert.All(game.Seats, viewer =>
            {
                var state = game.GetStateFor(viewer.Id)!;
                Assert.Null(state.PriorityPlayerId);
                var ownerView = state.Players.Single(p => p.Id == game.Alice.Id);
                var visibleExile = choice == "cancel" ? pendingExiles[..^1] : pendingExiles;
                Assert.Equal(visibleExile.Select(c => c.CardId), ownerView.Exile.Cards.Select(c => c.InstanceId));
                if (choice == "cancel")
                    Assert.Equal(hit.InstanceId, Assert.Single(state.Stack, entry => entry.IsBeingCast).Card!.InstanceId);
                Assert.DoesNotContain(ownerView.Library.Cards, c => c.InstanceId == prefix[0].CardId);
            });
            if (saveBeforeFaceChoice)
                prompt = await Answer(game, flow, prompt, new ChooseYesNoCommand(true));
            GameCommand command = choice switch
            {
                "cancel" => new CancelCastCommand(),
                "decline" => new ChooseYesNoCommand(false),
                "plain" => new ChooseYesNoCommand(true),
                _ => new ChooseModeCommand(Assert.Single(prompt.ModeOptions!, option =>
                    option.Text.Contains(choice, StringComparison.OrdinalIgnoreCase)).Index),
            };
            if (choice == "cancel") Assert.Contains(nameof(CancelCastCommand), prompt.ExpectedKinds);
            prompt = await Answer(game, flow, prompt, command);
            if (choice == "Tear")
            {
                Assert.Contains(nameof(ChooseTargetsCommand), prompt.ExpectedKinds);
                var anthem = game.Bob.Zones.Battlefield.CardsView.Single(c => c.Name == Anthem);
                prompt = await Answer(game, flow, prompt, new ChooseTargetsCommand([anthem.InstanceId]));
            }
            if (mana > 0)
            {
                Assert.Contains(nameof(ChooseManaCommand), prompt.ExpectedKinds);
                prompt = await Answer(game, flow, prompt, new ChooseManaCommand([]));
            }

            Assert.Contains(nameof(PassPriorityCommand), prompt.ExpectedKinds);
            Assert.Null(game.LiveStack.CurrentlyResolving);
            var movedTwice = pendingExiles.Select(r => r with { Incarnation = r.Incarnation + 1 }).ToArray();
            Assert.Equal(movedTwice[^1], hit.Ref);
            Assert.Equal(accept ? ZoneType.Stack : ZoneType.Hand, hit.Zone);
            Assert.Empty(game.Alice.Zones.Exile.CardsView);
            var expectedBottom = movedTwice[..^1];
            var actualBottom = trace.Events.Where(e => e.Step == "bottom").Select(e => e.Object).ToArray();
            actualBottom.Should().BeEquivalentTo(expectedBottom);
            var expectedLibrary = prefix.Concat(actualBottom).ToArray();
            Assert.Equal(expectedLibrary, Refs(game.Alice.Zones.Library.CardsView));
            Assert.All(trace.BottomViews, observed => Assert.Equal(expectedLibrary, observed));

            var expectedSteps = Enumerable.Repeat("exile", pendingExiles.Length)
                .Concat(accept ? ["stack", "cast"] : new[] { "hand" })
                .Concat(Enumerable.Repeat("bottom", expectedBottom.Length)).Append("discover");
            Assert.Equal(expectedSteps, trace.Events.Select(e => e.Step));
            Assert.Equal(pendingExiles.Select(r => r.CardId), trace.Events.Take(pendingExiles.Length).Select(e => e.Object.CardId));
            Assert.Equal(hit.Ref, trace.Events[^1].Object);
            if (accept)
            {
                var retained = Assert.IsType<Spell>(Assert.Single(game.LiveStack.GetAll()));
                Assert.Same(hit, retained.Card);
                Assert.Equal(retained.Id, Assert.Single(trace.Events, e => e.Step == "cast").SpellId);
                Assert.Equal(mana, retained.ManaSpent.Total);
                Assert.Equal(mana, game.Alice.Zones.Battlefield.CardsView.OfType<Land>().Count(l => l.IsTapped));
                Assert.Equal(choice == "Tear" ? "Tear" : Mouse, retained.Card!.Name);
                Assert.Equal(choice == "Tear" ? 1 : 2, SpellManaValue.Of(retained));
            }
            else Assert.Empty(game.LiveStack.GetAll());
            Assert.All(game.Seats.Where(p => p != game.Alice), viewer =>
            {
                var ownerView = game.GetStateFor(viewer.Id)!.Players.Single(p => p.Id == game.Alice.Id);
                Assert.DoesNotContain(ownerView.Hand.Cards, c => c.InstanceId == hit.InstanceId);
            });
            return Fingerprint(game);
        }
    }

    private sealed class DiscoveryTrace
    {
        internal readonly List<(string Step, ObjectRef Object, Guid? SpellId)> Events = [];
        internal readonly List<ObjectRef[]> BottomViews = [];

        internal DiscoveryTrace(GameFacade game)
        {
            game.EventBus.Subscribe<CardMovedEvent>(e =>
            {
                if (e.ArrivedCard is not Card card || card.Owner != game.Alice) return;
                var step = (e.FromZone, e.ToZone) switch
                {
                    (ZoneType.Library, ZoneType.Exile) => "exile",
                    (ZoneType.Exile, ZoneType.Stack) => "stack",
                    (ZoneType.Exile, ZoneType.Hand) => "hand",
                    (ZoneType.Exile, ZoneType.Library) => "bottom",
                    _ => null,
                };
                if (step is null) return;
                Events.Add((step, card.Ref, null));
                if (step == "bottom") BottomViews.Add(Refs(game.Alice.Zones.Library.CardsView));
            });
            game.EventBus.Subscribe<SpellCastEvent>(e =>
            {
                if (e.Spell.Card is Card card && card.Name != Source)
                {
                    Assert.IsType<TriggeredAbility>(game.LiveStack.CurrentlyResolving);
                    Assert.Null(game.GetState().PriorityPlayerId);
                    Events.Add(("cast", card.Ref, e.Spell.Id));
                }
            });
            game.EventBus.Subscribe<KeywordActionEvent>(e =>
            {
                if (e.Action != KeywordActionFamilies.Discover) return;
                Assert.Same(game.Alice, e.Player);
                Assert.Equal(3, e.Amount);
                var card = Assert.IsAssignableFrom<Card>(Assert.Single(e.Objects));
                Events.Add(("discover", card.Ref, null));
            });
        }
    }

    private static ObjectRef[] Refs(IEnumerable<ICard> cards) => cards.Cast<Card>().Select(c => c.Ref).ToArray();

    private static int NextOrderDraw(GameFacade game)
    {
        using var scope = game.Game.EnterScope();
        return GameRandomRegistry.ForOrder(game.Alice).Next(int.MaxValue);
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> StartDiscover(GameFacade game, Channel<PromptDto> flow, string name, int seed,
        string sourceName = Source, Func<PromptDto, bool>? finished = null)
    {
        var source = game.Alice.Zones.Hand.CardsView.Single(c => c.Name == sourceName);
        finished ??= prompt => CastOffer(prompt, name);
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await NextPrompt(flow);
        for (var i = 0; !finished(prompt) && i < 32; i++)
        {
            var canCast = prompt.PlayerId == game.Alice.Id && game.CurrentPhase == StepStateType.PreCombatMain
                && source.Zone == ZoneType.Hand && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand));
            var command = canCast ? LiveTable.Cast(source)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, flow, prompt, command);
        }

        Assert.True(finished(prompt));
        return prompt;
    }

    private static Task<PromptDto> NextPrompt(Channel<PromptDto> flow) =>
        flow.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> flow, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await NextPrompt(flow);
    }
}
