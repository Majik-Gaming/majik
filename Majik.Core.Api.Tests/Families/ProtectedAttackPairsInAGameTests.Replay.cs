using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ProtectedAttackPairsInAGameTests
{
    [Fact]
    public async Task SavingDuringTheShieldRestoresTheOfferAndReplaysTheSameAttack()
    {
        const int seed = 37;
        using var cancel = new CancellationTokenSource();
        using var live = Position();
        var offers = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => offers.Writer.TryWrite(prompt));
        var spell = Assert.Single(live.Alice.Zones.Hand.CardsView);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed), ct: cancel.Token);

        PromptDto proposed;
        while (true)
        {
            proposed = await offers.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (proposed.PlayerId == live.Bob.Id && proposed.AttackOptions is not null) break;
            var answer = proposed.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true ? LiveTable.Cast(spell)
                : proposed.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, proposed);
            await Submit(live, proposed, answer);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var restored = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: table => table.SubscribePrompts(p => restored.Writer.TryWrite(p)), ct: cancel.Token).WaitAsync(HangGuard.Bound);
        PromptDto offer;
        do { offer = await restored.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (offer.PlayerId != replay.Bob.Id || offer.AttackOptions is null);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        Assert.Equal(JsonSerializer.Serialize(proposed.AttackOptions), JsonSerializer.Serialize(offer.AttackOptions));
        Assert.Equal(await Declare(live, proposed, offers.Reader), await Declare(replay, offer, restored.Reader));
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var table = LiveTable.Create(new Seat(Battlefield: ["Plains"]),
                new Seat(Battlefield: ["Grizzly Bears"]), new Seat(), new Seat());
            var facade = table.Facade;
            facade.Place(facade.Alice, DefinitionBuild.Build(Definition("Replay Shield Fixture", "Instant", Shield), facade.Alice), ZoneType.Hand);
            return facade;
        }

        static async Task<(Guid Attacker, Guid Defender)> Declare(GameFacade table, PromptDto prompt, ChannelReader<PromptDto> channel)
        {
            var attacker = Assert.Single(prompt.AttackOptions!);
            Assert.DoesNotContain(table.Alice.Id, attacker.DefenderIds);
            var defender = table.Seats[2].Id;
            Assert.Contains(defender, attacker.DefenderIds);
            var attacks = new List<CreatureAttacksEvent>();
            table.EventBus.Subscribe<CreatureAttacksEvent>(attacks.Add);
            await Submit(table, prompt, new DeclareAttackersCommand([new(attacker.AttackerId, defender)]));
            _ = await channel.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            var attack = Assert.Single(attacks);
            return (attack.Attacker.InstanceId, attack.DefendingPlayer!.Id);
        }

        static string Fingerprint(GameFacade table) => StateFingerprint.Of(table.Seats, table.LiveStack,
            table.Triggers.PendingCount, includeStackIdentity: true);

        static Task Submit(GameFacade table, PromptDto prompt, GameCommand command) =>
            table.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
    }
}
