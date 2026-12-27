using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackedPlayerRewardsInAGameTests
{
    [Fact]
    public async Task AWaitingRewardReadsCombatIndependentlyInAFork()
    {
        using var live = OpponentAttackThresholdInAGameTests.Table(4);
        await Enchant(live, Opulence, live.Alice, live.Carol);
        var attacker = Assert.Single(await Attack(live, live.Bob, live.Carol, 1));
        var fork = PutCountersCostInAGameTests.Fork(live.Game);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open())
        {
            var copied = fork.State.CardMap[attacker.InstanceId];
            fork.Game.Services.Zones.MoveCardTo(copied, ZoneType.Graveyard);
            await fork.Driver.PriorityRoundAsync();
        }

        Assert.Single(Tokens(fork.Game.Players[0]));
        Assert.Empty(Tokens(fork.Game.Players[1]));
        Assert.Equal(ZoneType.Battlefield, attacker.Zone);
        await live.ResolveAsync();
        Assert.Single(Tokens(live.Alice));
        Assert.Single(Tokens(live.Bob));
    }

    [Fact]
    public async Task SavingWithTheRewardWaitingReplaysTheSameOrderedEntries()
    {
        const int seed = 5086;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var entries = new List<ObjectRef>();
        Record(live, entries);
        GameSnapshot? checkpoint = null;
        PromptDto? atCheckpoint = null;
        string? expected = null;
        table.Observe = prompt =>
        {
            if (checkpoint is null && live.LiveStack.GetAll().OfType<TriggeredAbility>().Any())
            {
                checkpoint = live.SaveSnapshot();
                atCheckpoint = prompt;
            }
            if (checkpoint is not null && live.LiveStack.IsEmpty && entries.Count == 2)
                expected ??= Fingerprint(live);
        };
        await table.RunAsync(_ => null);
        Assert.Empty(table.Problems);
        Assert.NotNull(checkpoint);
        Assert.NotNull(atCheckpoint);
        Assert.NotNull(expected);
        Assert.Equal(2, entries.Count);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(checkpoint))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        var replayed = new List<ObjectRef>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade, facade =>
        {
            facade.SubscribePrompts(next => prompts.Writer.TryWrite(next));
            Record(facade, replayed);
        }).WaitAsync(HangGuard.Bound);
        var next = await Next();
        while (prompts.Reader.TryRead(out var newer)) next = newer;
        Assert.Equal(atCheckpoint.PlayerId, next.PlayerId);
        Assert.Equal(atCheckpoint.ExpectedKinds, next.ExpectedKinds);
        while (!replay.LiveStack.IsEmpty)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
            next = await Next();
        }
        Assert.Equal(entries, replayed);
        Assert.Equal(expected, Fingerprint(replay));

        Task<PromptDto> Next() => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static LiveTable Position()
        {
            var made = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]), new Seat(Battlefield: [Opulence]),
                new Seat(), new Seat());
            made.Seed = seed;
            made.KeepOpeningHands = true;
            var aura = (Permanent)made.In(made.Bob, ZoneType.Battlefield, Opulence);
            aura.AttachAura(made.Facade.Seats[2]);
            var attacker = (Permanent)made.In(made.Alice, ZoneType.Battlefield, "Grizzly Bears");
            attacker.ClearSummoningSickness();
            made.AttackAnswer = prompt => prompt.PlayerId == made.Alice.Id
                ? new DeclareAttackersCommand([new(attacker.InstanceId, made.Facade.Seats[2].Id)]) : null;
            return made;
        }

        static void Record(GameFacade facade, List<ObjectRef> moved) =>
            facade.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true } token)
                    moved.Add(token.Ref);
            });

        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
    }
}
