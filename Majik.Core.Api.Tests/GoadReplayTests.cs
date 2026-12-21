using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot.Combat;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class GoadReplayTests
{
    private const int Seed = 5738;
    private const string CreatureName = "Grizzly Bears";

    [Fact]
    public async Task PrintedAttackRequirementReplaysThroughASeatDeparture()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = PrintedPosition();
        using var prompts = new Prompts(live);
        await live.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(Seed));
        var checkpoint = await prompts.NextAttack(p => SnapshotReplayTests.NextCommand(live, p));
        CheckPrintedPrompt(live, checkpoint, [live.Bob.Id, live.Seats[2].Id]);
        var saved = Save(live);
        var before = Fingerprint(live);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        Prompts? restoredPrompts = null;
        using var replay = await GameFacade.FromSnapshot(saved, PrintedPosition,
            onFacadeCreated: facade => restoredPrompts = new(facade)).WaitAsync(HangGuard.Bound);
        using var replayPrompts = restoredPrompts!;
        var restored = await replayPrompts.ReadAttack();
        Assert.Equal(before, Fingerprint(replay));
        Assert.Equal(checkpoint.PlayerId, restored.PlayerId);
        Assert.Equal(JsonSerializer.Serialize(checkpoint.AttackOptions), JsonSerializer.Serialize(restored.AttackOptions));
        CheckPrintedPrompt(replay, restored, [replay.Bob.Id, replay.Seats[2].Id]);

        await FinishPrintedCombat(live, prompts);
        await FinishPrintedCombat(replay, replayPrompts);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        Assert.Equal(JsonSerializer.Serialize(live.Log.Actions.Select(a => a with { At = DateTime.UnixEpoch })),
            JsonSerializer.Serialize(replay.Log.Actions.Select(a => a with { At = DateTime.UnixEpoch })));
    }

    private static GameFacade PrintedPosition() =>
        LiveTable.Create(new Seat(Battlefield: ["Crazed Goblin"]), new Seat(), new Seat()).Facade;

    private static void CheckPrintedPrompt(GameFacade table, PromptDto prompt, Guid[] defenders)
    {
        Assert.Equal(1, prompt.RequirementsToObey);
        var option = Assert.Single(prompt.AttackOptions!);
        Assert.Equal(Creature(table).InstanceId, option.AttackerId);
        Assert.True(option.MustAttack);
        Assert.Equal(defenders.Order(), option.DefenderIds.Order());
        Assert.Equal(defenders.Select(_ => 1), option.RequirementsByDefender);
    }

    private static async Task FinishPrintedCombat(GameFacade table, Prompts prompts)
    {
        await table.ConcedeAsync(table.Seats[2].Id).WaitAsync(HangGuard.Bound);
        var next = await prompts.ReadAttack();
        CheckPrintedPrompt(table, next, [table.Bob.Id]);
        var creature = Creature(table);
        var departed = table.Seats[2];
        await Assert.ThrowsAsync<InvalidOperationException>(() => prompts.Submit(next,
            new DeclareAttackersCommand([new(creature.InstanceId, departed.Id)])));
        await Assert.ThrowsAsync<InvalidOperationException>(() => prompts.Submit(next, new DeclareAttackersCommand([])));
        Assert.False(creature.IsTapped);
        var request = new AttackRequest(table.Alice, [creature], table.Seats, table.Services.Effects, table.Services.AttackRestrictions);
        var repair = request.Repair(new CombatPlan([new(creature, departed)]));
        Assert.Null(request.Check(repair));
        Assert.Same(table.Bob, Assert.Single(repair.Attackers).DefendingPlayerOrPlaneswalker);
        var attacks = new List<CreatureAttacksEvent>();
        table.EventBus.Subscribe<CreatureAttacksEvent>(attacks.Add);
        await prompts.Submit(next, new DeclareAttackersCommand([new(creature.InstanceId, table.Bob.Id)]));
        Assert.True(creature.IsTapped);
        Assert.Same(table.Bob, Assert.Single(attacks).DefendingPlayer);
        await prompts.PassUntilTurn(table.Game.TurnNumber + 1);
        Assert.Equal(19, table.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task CommandsRebuildGoadAndRepairTheSameAttackThroughASeatDeparture(int firstPlayerSlot)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var original = Position();
        using var originalPrompts = new Prompts(original);
        await original.StartFullGameAsync(firstPlayerSlot: firstPlayerSlot, rng: new GameRandom(Seed));

        // Apply in reverse seat order to distinguish turn order from action order.
        var toActivate = new Queue<Guid>(new[] { original.Seats[2].Id, original.Bob.Id });
        var checkpoint = await originalPrompts.NextAttack(prompt =>
        {
            if (toActivate.TryPeek(out var seat) && seat == prompt.PlayerId
                && prompt.LegalActions?.ActivatableAbilities.SingleOrDefault() is { } offer)
            {
                toActivate.Dequeue();
                return new ActivateAbilityCommand(offer.PermanentInstanceId, offer.AbilityId);
            }
            return SnapshotReplayTests.NextCommand(original, prompt);
        });
        Assert.Empty(toActivate);
        Assert.Equal(2, original.Log.Actions.Count(a => a.Command is ActivateAbilityCommand));
        var goaders = firstPlayerSlot == 0 ? new[] { original.Bob.Id, original.Seats[2].Id }
            : new[] { original.Seats[2].Id, original.Bob.Id };
        VerifyPrompt(original, checkpoint, beforeDeparture: true, goaders);
        var before = Fingerprint(original);
        var saved = Save(original);

        var afterDeparture = await Depart(original, originalPrompts, goaders);
        var savedAfterDeparture = Save(original);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        Prompts? restoredPrompts = null;
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: f => restoredPrompts = new(f)).WaitAsync(HangGuard.Bound);
        Assert.Equal(saved.Log.Count, replay.Log.Count);
        using var replayPrompts = restoredPrompts!;
        var replayCheckpoint = await replayPrompts.ReadAttack();
        VerifyPrompt(replay, replayCheckpoint, beforeDeparture: true, goaders);
        Assert.Equal(before, Fingerprint(replay));
        var replayAfterDeparture = await Depart(replay, replayPrompts, goaders);
        Assert.Equal(Fingerprint(original), Fingerprint(replay));

        using var rebuildIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var rebuild = await GameFacade.FromSnapshot(savedAfterDeparture, Position,
            onFacadeCreated: f => restoredPrompts = new(f)).WaitAsync(HangGuard.Bound);
        using var rebuildPrompts = restoredPrompts!;
        var rebuiltAfterDeparture = await rebuildPrompts.ReadAttack(p =>
            !Assert.Single(p.AttackOptions!).DefenderIds.Contains(rebuild.Seats[2].Id));
        VerifyPrompt(rebuild, rebuiltAfterDeparture, beforeDeparture: false, goaders);
        Assert.Equal(Fingerprint(original), Fingerprint(rebuild));

        await FinishCombat(original, originalPrompts, afterDeparture);
        await FinishCombat(replay, replayPrompts, replayAfterDeparture);
        await FinishCombat(rebuild, rebuildPrompts, rebuiltAfterDeparture);
        Assert.Equal(Fingerprint(original), Fingerprint(replay));
        Assert.Equal(Fingerprint(original), Fingerprint(rebuild));
        Assert.Equal(Standing(original), Standing(replay));
        Assert.Equal(Standing(original), Standing(rebuild));
    }

    [Fact]
    public async Task ATargetedAttackFiringReplaysItsChoiceAndCompelledAttack()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = TargetedPosition();
        using var prompts = new Prompts(live);
        var liveChoices = RecordTargets(live);
        await live.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(Seed));

        var attacker = Assert.Single(live.Alice.Zones.Battlefield.CardsView);
        var target = Assert.Single(live.Bob.Zones.Battlefield.CardsView);
        var first = await prompts.NextAttack(p => SnapshotReplayTests.NextCommand(live, p));
        await prompts.Submit(first, new DeclareAttackersCommand([new(attacker.InstanceId, live.Seats[2].Id)]));
        var checkpoint = await prompts.NextAttack(p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
            ? new ChooseTargetsCommand([target.InstanceId]) : SnapshotReplayTests.NextCommand(live, p));
        var saved = Save(live);
        var before = Fingerprint(live);
        VerifyCompelled(live, checkpoint, target.InstanceId);
        Assert.Equal((live.Alice.Id, target.InstanceId), Assert.Single(liveChoices));

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        Prompts? restoredPrompts = null;
        List<(Guid Controller, Guid Target)>? replayChoices = null;
        using var replay = await GameFacade.FromSnapshot(saved, TargetedPosition, onFacadeCreated: f =>
        {
            restoredPrompts = new(f);
            replayChoices = RecordTargets(f);
        }).WaitAsync(HangGuard.Bound);
        using var replayPrompts = restoredPrompts!;
        var restored = await replayPrompts.ReadAttack(p => p.PlayerId == replay.Bob.Id);
        VerifyCompelled(replay, restored, target.InstanceId);
        Assert.Equal(before, Fingerprint(replay));
        Assert.Equal(liveChoices, replayChoices!);
        Assert.Equal(JsonSerializer.Serialize(live.Log.Actions.Select(a => a with { At = DateTime.UnixEpoch })),
            JsonSerializer.Serialize(replay.Log.Actions.Select(a => a with { At = DateTime.UnixEpoch })));

        static GameFacade TargetedPosition()
        {
            var table = LiveTable.Create(new Seat(), new Seat(Battlefield: [CreatureName]), new Seat());
            table.PlaceBuilt(table.Alice, TargetedGoadInAGameTests.BuildPrinted(table.Alice));
            return table.Facade;
        }

        static List<(Guid Controller, Guid Target)> RecordTargets(GameFacade game)
        {
            List<(Guid, Guid)> observed = [];
            game.EventBus.Subscribe<TargetsChosenEvent>(e =>
                observed.Add((e.TargetingController.Id,
                    Assert.IsAssignableFrom<ICard>(Assert.IsType<Majik.Core.Targeting.Target>(Assert.Single(e.Targets)).TargetObject).InstanceId)));
            return observed;
        }

        static void VerifyCompelled(GameFacade game, PromptDto prompt, Guid chosen)
        {
            Assert.Equal(game.Bob.Id, prompt.PlayerId);
            var offer = Assert.Single(prompt.AttackOptions!);
            Assert.Equal(chosen, offer.AttackerId);
            Assert.True(offer.MustAttack);
            Assert.Equal(2, prompt.RequirementsToObey);
            var byDefender = offer.DefenderIds.Zip(offer.RequirementsByDefender!).ToDictionary();
            Assert.Equal(1, byDefender[game.Alice.Id]);
            Assert.Equal(2, byDefender[game.Seats[2].Id]);
            var creature = Assert.Single(game.GetStateFor(game.Bob.Id)!.Players
                .Single(p => p.Id == game.Bob.Id).Battlefield.Cards);
            Assert.Equal(new[] { game.Alice.Id }, creature.GoaderIds);
        }
    }

    [Fact]
    public async Task TheGoadedAttackDamageReplaysWithItsSourceGoadersAndStanding()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = AncestorPosition();
        using var prompts = new Prompts(live);
        var liveHits = RecordHits(live);
        await live.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(Seed));

        var attacker = Assert.Single(live.Alice.Zones.Battlefield.CardsView);
        var target = Assert.Single(live.Bob.Zones.Battlefield.CardsView);
        var first = await prompts.NextAttack(p => SnapshotReplayTests.NextCommand(live, p));
        await prompts.Submit(first, new DeclareAttackersCommand([new(attacker.InstanceId, live.Seats[2].Id)]));
        var compelled = await prompts.NextAttack(p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
            ? new ChooseTargetsCommand([target.InstanceId]) : SnapshotReplayTests.NextCommand(live, p));
        await prompts.Submit(compelled, new DeclareAttackersCommand([new(target.InstanceId, live.Seats[2].Id)]));
        await prompts.PassUntilTurn(live.Game.TurnNumber + 1);
        var hit = Assert.Single(liveHits, h => h.Source == target.InstanceId && h.Recipient == live.Bob.Id);
        Assert.Equal(1, hit.Amount);
        var saved = Save(live);
        var before = Fingerprint(live);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        Prompts? restoredPrompts = null;
        List<(Guid Source, Guid Recipient, int Amount)>? replayHits = null;
        using var replay = await GameFacade.FromSnapshot(saved, AncestorPosition, onFacadeCreated: f =>
        {
            restoredPrompts = new(f);
            replayHits = RecordHits(f);
        }).WaitAsync(HangGuard.Bound);
        using var replayPrompts = restoredPrompts!;
        Assert.Equal(before, Fingerprint(replay));
        Assert.Equal(liveHits, replayHits!);
        Assert.Equal(Standing(live), Standing(replay));
        Assert.Equal(new[] { live.Alice.Id }, Assert.Single(replay.GetStateFor(replay.Bob.Id)!.Players
            .Single(p => p.Id == replay.Bob.Id).Battlefield.Cards).GoaderIds);

        static GameFacade AncestorPosition() => LiveTable.Create(new Seat(Battlefield: ["Vengeful Ancestor"]),
            new Seat(Battlefield: [CreatureName]), new Seat()).Facade;

        static List<(Guid Source, Guid Recipient, int Amount)> RecordHits(GameFacade game)
        {
            List<(Guid, Guid, int)> observed = [];
            game.EventBus.Subscribe<DamageDealtEvent>(e =>
            {
                if (e.TargetPlayer is { } player && e.SourceCard is { } card)
                    observed.Add((card.InstanceId, player.Id, e.Amount));
            });
            return observed;
        }
    }

    private static GameFacade Position()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [CreatureName]), new Seat(), new Seat(), new Seat());
        var creature = Creature(table.Facade);
        creature.MarkFaceDown();
        foreach (var seat in table.Facade.Seats.Skip(1).Take(2))
        {
            var source = new Artifact("Goad source", "{1}");
            source.AddAbility(new ActivatedAbility(source, seat, effects:
                [Effect.WithContext("Goad it", context =>
                    new GoadEffect(DurationDef.UntilYourNextTurn).Apply(context, [creature]))]));
            table.PlaceBuilt(seat, source);
        }
        return table.Facade;
    }

    private static Permanent Creature(GameFacade table) =>
        Assert.IsAssignableFrom<Permanent>(Assert.Single(table.Alice.Zones.Battlefield.GetCards()));

    private static void VerifyPrompt(GameFacade table, PromptDto prompt, bool beforeDeparture, Guid[] goaders)
    {
        var creature = Creature(table);
        Assert.Equal(table.Alice.Id, prompt.PlayerId);
        Assert.Equal(4, prompt.RequirementsToObey);
        var option = Assert.Single(prompt.AttackOptions!);
        Assert.Equal(creature.InstanceId, option.AttackerId);
        Assert.True(option.MustAttack);
        var expected = beforeDeparture
            ? new[] { (table.Bob.Id, 3), (table.Seats[2].Id, 3), (table.Seats[3].Id, 4) }
            : new[] { (table.Bob.Id, 3), (table.Seats[3].Id, 4) };
        Assert.Equal(expected.OrderBy(pair => pair.Item1),
            option.DefenderIds.Zip(option.RequirementsByDefender!).OrderBy(pair => pair.First));

        IReadOnlyList<Guid>? sharedGoaders = null;
        foreach (var viewer in table.Seats.Where(seat => !seat.HasLost))
        {
            var snapshot = Assert.Single(table.GetStateFor(viewer.Id)!.Players
                .Single(p => p.Id == table.Alice.Id).Battlefield.Cards);
            Assert.Equal(goaders, snapshot.GoaderIds);
            sharedGoaders ??= snapshot.GoaderIds;
            Assert.Same(sharedGoaders, snapshot.GoaderIds);
            Assert.True(snapshot.IsFaceDown);
            Assert.Null(snapshot.FaceDownCard?.GoaderIds);
            if (viewer.Id == table.Alice.Id) continue;
            Assert.Equal(StateSnapshotter.FaceDownName, snapshot.Name);
            Assert.NotEqual(creature.InstanceId, snapshot.InstanceId);
            Assert.Null(snapshot.FaceDownCard);
            Assert.DoesNotContain(CreatureName, JsonSerializer.Serialize(snapshot, JsonSerializerOptions.Web));
        }
    }

    private static async Task<PromptDto> Depart(GameFacade table, Prompts prompts, Guid[] goaders)
    {
        await table.ConcedeAsync(table.Seats[2].Id).WaitAsync(HangGuard.Bound);
        var next = await prompts.ReadAttack();
        VerifyPrompt(table, next, beforeDeparture: false, goaders);
        return next;
    }

    private static async Task FinishCombat(GameFacade table, Prompts prompts, PromptDto prompt)
    {
        var creature = Creature(table);
        var staleDefender = table.Seats[2];
        var stale = new DeclareAttackersCommand([new(creature.InstanceId, staleDefender.Id)]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => prompts.Submit(prompt, stale));
        var plan = new CombatPlan([new(creature, staleDefender)]);
        var request = new AttackRequest(table.Alice, [creature], table.Seats, table.Services.Effects,
            table.Services.AttackRestrictions);
        var context = new GameContext(table.Alice, table.Seats, table.Alice, table.Game.TurnNumber,
            null, table.LiveStack).Declaring(request);
        Assert.NotNull(request.Check(plan));
        var repaired = LegalAttacks.Ensure(context, plan);
        Assert.Null(request.Check(repaired));
        var attack = Assert.Single(repaired.Attackers);
        Assert.Same(table.Seats[3], attack.DefendingPlayerOrPlaneswalker);

        var attacks = new List<CreatureAttacksEvent>();
        table.EventBus.Subscribe<CreatureAttacksEvent>(attacks.Add);
        await prompts.Submit(prompt, new DeclareAttackersCommand([new(attack.Attacker.InstanceId, table.Seats[3].Id)]));
        var declared = Assert.Single(attacks);
        Assert.Same(table.Seats[3], declared.DefendingPlayer);
        await prompts.PassUntilTurn(table.Game.TurnNumber + 1);
        Assert.Equal(18, table.Seats[3].LifeTotal);
        Assert.Equal(new[] { staleDefender.Id }, Assert.Single(table.GetStateFor(table.Alice.Id)!
            .Players[0].Battlefield.Cards).GoaderIds);
    }

    private static string Fingerprint(GameFacade table) =>
        StateFingerprint.Of(table.Seats, table.LiveStack, table.Triggers.PendingCount, includeStackIdentity: true);

    private static string Standing(GameFacade table) => JsonSerializer.Serialize(table.GetState().Standing);

    private static GameSnapshot Save(GameFacade table) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(table.SaveSnapshot()))!;

    private sealed class Prompts : IDisposable
    {
        private readonly GameFacade _table;
        private readonly Channel<PromptDto> _queue = Channel.CreateUnbounded<PromptDto>();
        private readonly IDisposable _subscription;

        public Prompts(GameFacade table)
        {
            _table = table;
            _subscription = table.SubscribePrompts(p => _queue.Writer.TryWrite(p));
        }

        public async Task<PromptDto> NextAttack(Func<PromptDto, GameCommand> answer)
        {
            while (true)
            {
                var p = await Read();
                if (p.AttackOptions is not null) return p;
                await Submit(p, answer(p));
            }
        }

        public async Task<PromptDto> ReadAttack(Func<PromptDto, bool>? matches = null)
        {
            while (true)
            {
                var p = await Read();
                if (p.AttackOptions is not null && (matches?.Invoke(p) ?? true)) return p;
            }
        }

        public async Task PassUntilTurn(int turn)
        {
            while (true)
            {
                var p = await Read();
                if (_table.GetState().TurnNumber == turn) return;
                await Submit(p, SnapshotReplayTests.NextCommand(_table, p));
            }
        }

        private Task<PromptDto> Read() => _queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        public Task Submit(PromptDto p, GameCommand command) =>
            _table.SubmitAsync(command with { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);

        public void Dispose() => _subscription.Dispose();
    }
}
