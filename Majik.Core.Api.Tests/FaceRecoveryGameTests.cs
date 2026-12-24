using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class FaceRecoveryGameTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CurrentFableSaveRestoresResolvedChapterAtEmptyStackPriority(bool logOnly)
    {
        const string name = "Fable of the Mirror-Breaker";
        GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [name], Battlefield: ["Mountain", "Mountain", "Mountain"]), new Seat()).Facade;
        using var ids = Majik.Core.Game.DeterministicIdScope.Push(new Majik.Core.Game.DeterministicIdSource(12));
        using var original = Position();
        var fable = original.Alice.Zones.Hand.GetCards().Single();
        var saved = await Drive(original, p =>
            p.LegalActions?.CastableCardIds.Contains(fable.InstanceId) == true ? LiveTable.Cast(fable) : Default(p),
            p => p.LegalActions != null && original.LiveStack.Count == 0 &&
                original.Alice.Zones.Battlefield.GetCards().Any(c => c.Name == "Goblin Shaman Token"));
        var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(saved);
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<GameSnapshot>(bytes)!;
        snapshot.EngineBuildId.Should().Be(GameSnapshot.CurrentEngineBuildId);
        using var restored = logOnly ? await GameFacade.Rehydrate(Position, snapshot.Seed, snapshot.Log, snapshot.EngineBuildId)
            : await GameFacade.FromSnapshot(snapshot, Position);
        var prioritySlot = snapshot.SeatIds!.ToList().IndexOf(snapshot.State.PriorityPlayerId!.Value);
        restored.RemoteAgentOf(restored.Seats[prioritySlot].Id).ExpectedCommandKinds.Should().Contain(typeof(PassPriorityCommand));
        restored.Log.Count.Should().Be(snapshot.Log.Count);
        restored.LiveStack.Count.Should().Be(0);
        restored.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Goblin Shaman Token");
        restored.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == name)
            .SagaState!.LoreCounters.Should().Be(1);
        restored.GetState().Phase.Should().Be(saved.State.Phase);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task ResumesAtTheSavedPrompt(bool logOnly, bool firstPrompt)
    {
        GameFacade Position() => LiveTable.Create(new Seat(Hand: ["Fable of the Mirror-Breaker"]), new Seat()).Facade;
        using var ids = Majik.Core.Game.DeterministicIdScope.Push(new Majik.Core.Game.DeterministicIdSource(12));
        using var original = Position();
        PromptDto? expected = null;
        var saved = await Drive(original, Default, p =>
        {
            if (!firstPrompt && p.LegalActions is null) return false;
            expected = p;
            return true;
        }, startingSeat: 1);
        (saved.Log.Count == 0).Should().Be(firstPrompt);
        using var restored = logOnly ? await GameFacade.Rehydrate(Position, saved.Seed, saved.Log, saved.EngineBuildId, saved.StartingSeat!.Value)
            : await GameFacade.FromSnapshot(saved, Position);
        var seat = restored.Seats.Single(s => restored.RemoteAgentOf(s.Id).HasPending);
        restored.Seats.ToList().IndexOf(seat).Should().Be(original.Seats.ToList().FindIndex(s => s.Id == expected!.PlayerId));
        restored.RemoteAgentOf(seat.Id).ExpectedCommandKinds!.Select(t => t.Name).Should().Equal(expected!.ExpectedKinds);
        restored.GetState().Phase.Should().Be(saved.State.Phase);
        restored.Log.Count.Should().Be(saved.Log.Count);
    }

    [Fact]
    public async Task TargetsTheSecondPrintingBeforeOnlyThatDelverTransforms()
    {
        GameFacade Position() => LiveTable.Create(new Seat(Hand: ["Snakeskin Veil"],
            Battlefield: ["Delver of Secrets", "Delver of Secrets", "Forest"],
            Library: [.. Enumerable.Repeat("Lightning Bolt", 30)], Wastes: 0), new Seat()).Facade;
        using var original = Position();
        var delvers = original.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.Name == "Delver of Secrets").ToArray();
        var veil = original.Alice.Zones.Hand.GetCards().Single();
        var cast = false;
        var saved = await Drive(original, p =>
        {
            if (p.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
                return new OrderTriggersCommand(p.TriggerOptions!.Select(t => t.TriggerId).ToArray());
            if (p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                return new ChooseTargetsCommand([delvers[1].InstanceId]);
            if (p.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
                return new ChooseYesNoCommand(original.Alice.Game!.Services.Stack.CurrentlyResolving is ITriggeredAbility a
                    && ReferenceEquals(a.Source, delvers[1]));
            if (p.LegalActions?.CastableCardIds.Contains(veil.InstanceId) == true && !cast && p.PlayerId == original.Alice.Id)
            {
                cast = true;
                return new CastSpellCommand(veil.InstanceId, [], null, null);
            }
            return Default(p);
        }, p => p.LegalActions is not null && delvers[1].MdfcState?.IsBackFace == true && delvers[0].MdfcState?.IsBackFace == false
            && original.Alice.Game!.Services.Stack.Count == 0 && cast);
        var key = saved.InstanceKeys![delvers[1].InstanceId];
        var target = saved.Log.Single(l => l.Command is ChooseTargetsCommand);
        target.Operands!.Single().Key.Should().Be(key);
        using var replay = await GameFacade.FromSnapshot(saved, Position);
        var board = replay.GetStateFor(replay.Bob.Id)!.Players[0].Battlefield.Cards;
        var front = board.Single(c => c.Name == "Delver of Secrets");
        var back = board.Single(c => c.Name == "Insectile Aberration");
        front.Keywords.Should().NotContain("Flying");
        front.FaceStatus!.UpFaceOrdinal.Should().Be(0);
        back.Counters!.Values.Sum().Should().Be(1);
        back.Keywords.Should().Contain("Flying");
        back.FaceStatus!.UpFaceOrdinal.Should().Be(1);
        back.InstanceId.Should().NotBe(delvers[1].InstanceId);
        replay.SaveSnapshot().InstanceKeys![back.InstanceId].Should().Be(key);
        replay.Log.Actions.Select(a => a.Command).OfType<ChooseTargetsCommand>().Single().TargetInstanceIds.Should().Equal(back.InstanceId);
        var next = replay.Seats.Single(seat => replay.RemoteAgentOf(seat.Id).HasPending);
        await replay.SubmitAsync(new PassPriorityCommand { PlayerId = next.Id });
    }

    [Fact]
    public async Task ReplaysAnUnlockUsingTheNewOfferId()
    {
        GameFacade Position() => LiveTable.Create(new Seat(Battlefield: ["Bottomless Pool // Locker Room", "Island"]), new Seat()).Facade;
        using var original = Position();
        UnlockDoorOptionDto? chosen = null;
        var saved = await Drive(original, p =>
        {
            if (chosen is null && p.LegalActions?.UnlockDoorOptions?.SingleOrDefault() is { } door)
            {
                chosen = door;
                return new UnlockDoorCommand(door.PermanentInstanceId, door.Id);
            }
            if (p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return new ChooseTargetsCommand([]);
            return Default(p);
        }, p => chosen is not null && p.LegalActions is not null && original.Alice.Zones.Battlefield.GetCards().Any(c => c.Name == "Bottomless Pool"));
        using var replay = await GameFacade.FromSnapshot(saved, Position);
        var accepted = replay.Log.Actions.Single(a => a.Command is UnlockDoorCommand);
        ((UnlockDoorCommand)accepted.Command).OptionId.Should().NotBe(chosen!.Id);
        accepted.OfferedChoice!.Ordinal.Should().Be(0);
        replay.GetStateFor(replay.Bob.Id)!.Players[0].Battlefield.Cards.Single(c => c.Name == "Bottomless Pool")
            .FaceStatus!.UnlockedDoorOrdinals.Should().Equal(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACancelledLibraryCastKeepsItsMillThenRetriesAndReplays(int seats)
    {
        const string name = "Deadly Dispute";
        var actor = new Seat(Battlefield: ["Courser of Kruphix", "Swamp", "Grizzly Bears"],
            Library: Enumerable.Repeat(name, 16).ToArray(), Wastes: 0);
        GameFacade Position()
        {
            var table = seats == 4 ? LiveTable.Create(actor, new Seat(), new Seat(), new Seat()) : LiveTable.Create(actor, new Seat());
            LibraryTopSnapshotTests.AddMillManaSource(table);
            using var scope = table.Facade.Game.EnterScope();
            LibraryTopPlayPermissions.AddGrant(new object(), table.Alice, TopPlayFilter.Any);
            return table.Facade;
        }

        using var original = Position();
        var alice = original.Alice;
        var swamp = alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == "Swamp");
        var bears = alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == "Grizzly Bears");
        var mill = alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == "Milling mana source");
        Card[]? initial = null;
        ICard[]? reversedOrder = null;
        GameStateDto? reverseView = null;
        CastReversedEvent? reversal = null;
        ObjectRef initialRef = default, reversedRef = default;
        var announcements = new List<(ZoneType From, ZoneType To)>();
        var keptMana = 0;
        var returnedSwamp = false;
        var attempts = 0;
        var cast = false;

        original.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == initial?[0]) announcements.Add((move.FromZone, move.ToZone));
        });
        original.EventBus.Subscribe<SpellCastEvent>(spell => cast = spell.Spell.Card == initial?[0]);
        original.EventBus.Subscribe<CastReversedEvent>(eventData =>
        {
            if (eventData.Card != initial?[0]) return;
            reversal = eventData;
            reversedRef = initial[0].Ref;
            reversedOrder = alice.Zones.Library.CardsView.ToArray();
            reverseView = original.GetState();
            keptMana = alice.ManaPool.Total;
            returnedSwamp = !swamp.IsTapped;
        });

        var saved = await Drive(original, prompt =>
        {
            if (prompt.PlayerId != alice.Id) return Default(prompt);
            if (attempts < 2 && prompt.LegalActions?.CastableCardIds.Contains(alice.Zones.Library.CardsView[0].InstanceId) == true)
            {
                initial ??= alice.Zones.Library.CardsView.Cast<Card>().ToArray();
                initialRef = attempts == 0 ? initial[0].Ref : initialRef;
                attempts++;
                return LiveTable.Cast(initial[0]);
            }
            if (prompt.ManaPayment is not null)
                return new ChooseManaCommand(attempts == 1 ? [mill.InstanceId, swamp.InstanceId] : [swamp.InstanceId]);
            if (prompt.ChoiceView is { } choice)
                return attempts == 1 ? new CancelCastCommand() : new ChoiceCommand(choice.Kind, [bears.InstanceId]);
            return Default(prompt);
        }, prompt => cast && prompt.LegalActions is not null);

        Assert.NotNull(initial);
        Assert.NotNull(reversedOrder);
        Assert.NotNull(reverseView);
        Assert.NotNull(reversal);
        Assert.Equal(2, attempts);
        Assert.Equal(initialRef, reversedRef);
        Assert.Equal(initial.Take(1).Concat(initial.Skip(2)), reversedOrder);
        Assert.Empty(reverseView.Stack);
        Assert.Equal(initial[0].InstanceId, reverseView.Players[0].Library.Cards[0].InstanceId);
        Assert.Contains(reversal.Kept, item => item.Contains("moved cards of a library", StringComparison.Ordinal));
        Assert.Equal(1, keptMana);
        Assert.True(returnedSwamp);
        Assert.Equal([(ZoneType.Library, ZoneType.Stack)], announcements);
        Assert.Equal([initial[1], bears], alice.Zones.Graveyard.CardsView);
        Assert.Equal(initial.Skip(2), alice.Zones.Library.CardsView);

        using var replay = await GameFacade.FromSnapshot(saved, Position);
        var replayed = replay.SaveSnapshot();
        var replaySpell = Assert.Single(replay.GetState().Stack);
        Assert.NotNull(saved.InstanceKeys);
        Assert.NotNull(replayed.InstanceKeys);
        Assert.Equal(saved.InstanceKeys[initial[0].InstanceId], replayed.InstanceKeys[replaySpell.SourceCardId!.Value]);
        Assert.Equal(initial.Skip(2).Select(card => saved.InstanceKeys[card.InstanceId]),
            replay.Alice.Zones.Library.CardsView.Select(card => replayed.InstanceKeys[card.InstanceId]));
        Assert.Equal([saved.InstanceKeys[initial[1].InstanceId], saved.InstanceKeys[bears.InstanceId]],
            replay.Alice.Zones.Graveyard.CardsView.Select(card => replayed.InstanceKeys[card.InstanceId]));
    }

    [Fact]
    public async Task CommanderPaymentCheckpointReplaysAnnouncedXAndCancellation()
    {
        const string armor = "Tangleweave Armor", host = "Grizzly Bears", commander = "The Goose Mother";
        static GameFacade Position()
        {
            var table = LiveTable.CreateCommander(
                new Seat(Battlefield: [armor, host, "Island", "Forest", "Forest", "Forest", "Forest"]),
                commander, new Seat(), "Isamaru, Hound of Konda");
            ((Permanent)table.In(table.Alice, ZoneType.Battlefield, armor))
                .AttachTo((Permanent)table.In(table.Alice, ZoneType.Battlefield, host));
            return table.Facade;
        }

        using var original = Position();
        var proposed = original.Alice.Zones.Command.CardsView.Single();
        var saved = await Drive(original, prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChooseXCommand))) return new ChooseXCommand(3);
            if (prompt.LegalActions?.CastableCardIds.Contains(proposed.InstanceId) == true)
                return LiveTable.Cast(proposed);
            return Default(prompt);
        }, prompt => prompt.ManaPayment is not null);
        AssertPending(saved.State);

        using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);
        AssertPending(replay.GetState());
        var reversal = new TaskCompletionSource<GameStateDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        replay.EventBus.Subscribe<CastReversedEvent>(_ => reversal.TrySetResult(replay.GetState()));
        await replay.SubmitAsync(new CancelCastCommand { PlayerId = replay.Alice.Id }).WaitAsync(HangGuard.Bound);
        var cancelled = await reversal.Task.WaitAsync(HangGuard.Bound);
        Assert.Empty(cancelled.Stack);
        Assert.Equal(commander, Assert.Single(cancelled.Players[0].Command!.Cards).Name);
        Assert.Equal(4, cancelled.Players[0].Battlefield.Cards.Single(card => card.Name == host).Power);

        static void AssertPending(GameStateDto state)
        {
            var spell = Assert.Single(state.Stack);
            Assert.True(spell.IsBeingCast);
            Assert.Equal(5, spell.Card?.ManaValue);
            var bearer = state.Players[0].Battlefield.Cards.Single(card => card.Name == host);
            Assert.Equal((7, 7), ((int?)bearer.Power, (int?)bearer.Toughness));
        }
    }

    internal static GameCommand Default(PromptDto p) => p.ExpectedKinds.First() switch
    {
        nameof(MulliganCommand) => new MulliganCommand(true),
        nameof(ChooseManaCommand) => new ChooseManaCommand([]),
        nameof(DeclareAttackersCommand) => new DeclareAttackersCommand([]),
        nameof(DeclareBlockersCommand) => new DeclareBlockersCommand([]),
        _ when p.ExpectedKinds.Contains(nameof(PassPriorityCommand)) => new PassPriorityCommand(),
        _ => throw new InvalidOperationException(string.Join("/", p.ExpectedKinds)),
    };

    internal static async Task<GameSnapshot> Drive(GameFacade facade, Func<PromptDto, GameCommand> answer, Func<PromptDto, bool> done, int startingSeat = 0)
    {
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        using var timeout = new CancellationTokenSource(HangGuard.Bound);
        var answered = 0;
        try
        {
            // SubmitAsync does not watch its token while the game runs: bound each wait.
            await facade.StartFullGameAsync(firstPlayerSlot: startingSeat, rng: new GameRandom(12), ct: timeout.Token)
                .WaitAsync(timeout.Token);
            for (int i = 0; i < 250; i++)
            {
                var p = await prompts.Reader.ReadAsync(timeout.Token);
                if (done(p)) return facade.SaveSnapshot();
                await facade.SubmitAsync(answer(p) with { PlayerId = p.PlayerId }, timeout.Token)
                    .WaitAsync(timeout.Token);
                answered++;
            }
            throw new InvalidOperationException("Expected checkpoint was never reached.");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw HangGuard.Hung($"the checkpoint, {answered} prompts answered");
        }
        finally { await timeout.CancelAsync(); }
    }
}
