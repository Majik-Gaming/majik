using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class AttachedRestrictionReplayTests
{
    private const int Seed = 6247;

    [Fact]
    public async Task TheRecordedMoveRebuildsTheLiveHostAndTheSameCombat()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var original = table.Facade;
        var first = Find(original, "Hill Giant");
        var second = Find(original, "Runeclaw Bear");
        var blocker = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, "Invisibility");
        var mover = Find(original, "Aura mover");
        table.PreferTargets.Add(first.InstanceId);
        table.Attack.AddRange([first.InstanceId, second.InstanceId]);
        table.Blocks.Add((blocker.InstanceId, first.InstanceId));
        GameSnapshot? beforeMove = null, afterMove = null;
        string? beforeFingerprint = null, afterFingerprint = null;
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(DeclareBlockersCommand))) return;
            VerifyOffer(prompt, first.InstanceId);
            afterMove = original.SaveSnapshot();
            afterFingerprint = Fingerprint(original);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(aura), () =>
        {
            Assert.Same(first, aura.AttachedTo);
            beforeMove = original.SaveSnapshot();
            beforeFingerprint = Fingerprint(original);
            return new ActivateAbilityCommand(mover.InstanceId, mover.Abilities.OfType<ActivatedAbility>().Single().Id);
        }), maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.Same(second, aura.AttachedTo);
        Assert.Equal(18, table.Bob.LifeTotal);

        await Rebuild(Assert.IsType<GameSnapshot>(beforeMove), Assert.IsType<string>(beforeFingerprint), first.InstanceId, finishCombat: false);
        await Rebuild(Assert.IsType<GameSnapshot>(afterMove), Assert.IsType<string>(afterFingerprint), second.InstanceId, finishCombat: true);

        async Task Rebuild(GameSnapshot snapshot, string fingerprint, Guid host, bool finishCombat)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            IDisposable? subscription = null;
            using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
                onFacadeCreated: f => subscription = f.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            using var replaySubscription = subscription;
            Assert.Equal(fingerprint, Fingerprint(replay));
            Assert.Equal(host, Find(replay, "Invisibility").AttachedTo?.InstanceId);
            if (!finishCombat) return;

            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (!prompt.ExpectedKinds.Contains(nameof(DeclareBlockersCommand)))
                prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            VerifyOffer(prompt, first.InstanceId);
            var actions = replay.Log.Count;
            await Assert.ThrowsAsync<InvalidOperationException>(() => replay.SubmitAsync(
                new DeclareBlockersCommand([new(blocker.InstanceId, second.InstanceId)]) { PlayerId = prompt.PlayerId }));
            Assert.Equal(actions, replay.Log.Count);
            Assert.Equal(fingerprint, Fingerprint(replay));
            await replay.SubmitAsync(new DeclareBlockersCommand([new(blocker.InstanceId, first.InstanceId)])
                { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            while (replay.Bob.LifeTotal == 20)
            {
                prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                await replay.SubmitAsync(SnapshotReplayTests.NextCommand(replay, prompt) with { PlayerId = prompt.PlayerId })
                    .WaitAsync(HangGuard.Bound);
            }
            Assert.Equal(table.Bob.LifeTotal, replay.Bob.LifeTotal);
        }

        void VerifyOffer(PromptDto prompt, Guid offeredAttacker)
        {
            // CR 509.1b: after the attachment changes, the Bear may block only the old host.
            var option = Assert.Single(prompt.BlockOptions!, option => option.BlockerId == blocker.InstanceId);
            Assert.Equal(offeredAttacker, Assert.Single(option.AttackerIds));
        }
    }

    private static LiveTable Position()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Invisibility"], Battlefield: ["Island", "Island", "Hill Giant", "Runeclaw Bear"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        table.KeepOpeningHands = true;
        var mover = new Artifact("Aura mover", "{1}");
        mover.AddAbility(new ActivatedAbility(mover, table.Alice, effects:
        [
            // CR 303.4, 701.3: the fixture offers one attachment move through the stack.
            Effect.WithContext("Move the Aura", _ =>
                Find(table.Facade, "Invisibility").AttachTo(Find(table.Facade, "Runeclaw Bear"))),
        ]));
        table.PlaceBuilt(table.Alice, mover);
        return table;
    }

    private static Permanent Find(GameFacade game, string name) =>
        (Permanent)game.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == name);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
