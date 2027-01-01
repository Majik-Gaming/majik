using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SneakInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASaveWithTheSpellOnTheStackBringsItBackAttackingTheSamePlayer(int seats)
    {
        // CR 702.190b. The player who was attacked is part of what the spell remembers.
        const int seed = 7588;
        LiveTable Position()
        {
            var mine = new Seat(Hand: [Saki], Battlefield: ["Memnite", "Swamp", "Swamp"]);
            var table = seats == 2 ? LiveTable.Create(mine, new Seat()) : LiveTable.Create(mine, new Seat(), new Seat(), new Seat());
            table.Seed = seed;
            table.KeepOpeningHands = true;
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var attacker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        var card = (Permanent)table.In(table.Alice, ZoneType.Hand, Saki);
        var defender = live.Seats[^1];
        table.AttackAnswer = prompt => prompt.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand([new AttackerDeclarationDto(attacker.InstanceId, defender.Id)]) : null;
        CastOptionDto? offer = null;
        GameSnapshot? saved = null;
        string? pending = null;
        table.Observe = prompt =>
        {
            if (saved is not null || table.StackCount == 0 || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            pending = Fingerprint(live);
            saved = live.SaveSnapshot();
        };

        await table.RunAsync(prompt =>
        {
            if (offer is not null || prompt.LegalActions?.CastOptions?.SingleOrDefault(option => option.Kind == "Sneak") is not { } found) return null;
            offer = found;
            return new CastSpellCommand(card.InstanceId, [], null, null, found.Id);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(offer);
        Assert.Equal(card.InstanceId, offer.CardInstanceId);
        Assert.Contains("return an unblocked attacker you control", offer.Label, StringComparison.Ordinal);
        Assert.NotNull(saved);
        Assert.Equal(17, defender.LifeTotal);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = System.Threading.Channels.Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        Assert.Equal(pending, Fingerprint(replay));
        Assert.Equal(StepStateType.DeclareBlockers, replay.CurrentPhase);
        while (replay.LiveStack.Count > 0)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var later)) prompt = later;
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        var arrived = (Permanent)replay.Seats[0].Zones.Battlefield.CardsView.Single(found => found.Name == Saki);
        Assert.True(arrived.IsTapped);
        Assert.Equal(replay.Seats[^1], CombatStatus.Of(arrived)!.DefenderOf(arrived));
    }

    private static string Fingerprint(GameFacade game) => StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
