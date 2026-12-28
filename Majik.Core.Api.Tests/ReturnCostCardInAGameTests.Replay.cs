using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed partial class ReturnCostCardInAGameTests
{
    [Theory]
    [InlineData(2, 2)]
    [InlineData(4, 100)]
    public async Task ReplayAtPaymentCanPickADifferentCreatureAndKeepsThePendingReturn(int seats, int count)
    {
        const int seed = 6810;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Battlefield, Guardian);
        var first = (Card)table.In(table.Alice, ZoneType.Battlefield, Bears);
        var second = (Card)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        GameSnapshot? atChoice = null;
        GameSnapshot? waiting = null;
        string? waitingFingerprint = null;
        ObjectRef? paid = null;
        table.ChoiceAnswer = prompt =>
        {
            if (!IsSacrificeChoice(prompt)) return null;
            Assert.Equal(count, prompt.Candidates!.Count);
            atChoice = live.SaveSnapshot();
            return new ChoiceCommand(prompt.ChoiceView!.Kind, [first.InstanceId]);
        };
        table.Observe = prompt =>
        {
            if (waiting is not null || first.Zone != ZoneType.Graveyard || !live.LiveStack.IsEmpty
                || prompt.LegalActions is null) return;
            paid = first.Ref;
            waiting = live.SaveSnapshot();
            waitingFingerprint = Fingerprint(live);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)), maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.NotEqual(paid, first.Ref);

        using var replay = await Restore(Assert.IsType<GameSnapshot>(waiting));
        Assert.Equal(waitingFingerprint, Fingerprint(replay));
        Assert.Equal(paid, replay.Game.TryGet(paid!.Value)?.Ref);
        using var finished = await Restore(live.SaveSnapshot());
        Assert.Equal(Fingerprint(live), Fingerprint(finished));

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(Assert.IsType<GameSnapshot>(atChoice),
            game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt)));
        PromptDto choice;
        do
        {
            choice = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        } while (!IsSacrificeChoice(choice));
        Assert.Equal(count, choice.Candidates!.Count);
        await fork.SubmitAsync(new ChoiceCommand(choice.ChoiceView!.Kind, [second.InstanceId])
            { PlayerId = choice.PlayerId }).WaitAsync(HangGuard.Bound);
        var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        Assert.NotNull(next.LegalActions);
        Assert.Contains(fork.Alice.Zones.Graveyard.CardsView, card => card.InstanceId == second.InstanceId);
        Assert.Contains(fork.Alice.Zones.Battlefield.CardsView, card => card.InstanceId == first.InstanceId);
        Assert.Equal(ZoneType.Battlefield, second.Zone);

        LiveTable Position()
        {
            var alice = new Seat(Battlefield:
                [Guardian, "Wastes", "Wastes", "Wastes", "Wastes", Bears, "Hill Giant", .. Enumerable.Repeat("Wind Drake", count - 2)]);
            var result = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            result.Seed = seed;
            result.KeepOpeningHands = true;
            return result;
        }

        async Task<GameFacade> Restore(GameSnapshot snapshot, Action<GameFacade>? attach = null)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade, attach).WaitAsync(HangGuard.Bound);
        }
    }

    [Fact]
    public async Task TheActivatingPlayerCanLeaveDuringTheSacrificeChoice()
    {
        var table = LiveTable.Create(
            new Seat(Battlefield: [Guardian, "Wastes", "Wastes", "Wastes", "Wastes", Bears]),
            new Seat(Battlefield: ["Hill Giant"]), new Seat(), new Seat());
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Battlefield, Guardian);
        var borrowed = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        live.Game.Services.Effects.Register(ControlEffects.Gain(borrowed, table.Alice));
        Task? leaving = null;
        table.Observe = prompt =>
        {
            if (prompt.PlayerId == table.Alice.Id && IsSacrificeChoice(prompt))
                leaving ??= live.ConcedeAsync(table.Alice.Id);
        };
        table.CancelPrompt = prompt => leaving is not null && prompt.PlayerId == table.Alice.Id;

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)))
            .WaitAsync(HangGuard.Bound);
        Assert.NotNull(leaving);
        await leaving.WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.True(table.Alice.HasLost);
        Assert.True(live.LiveStack.IsEmpty);
        Assert.Equal(ZoneType.Battlefield, borrowed.Zone);
        Assert.Same(table.Bob, borrowed.Controller);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlayerCanLeaveWhileThePayerOrdersTheReplacements(bool payerLeaves)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Guardian, "Wastes", "Wastes", "Wastes", "Wastes", Bears]),
            new Seat(), new Seat(), new Seat());
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Battlefield, Guardian);
        var creature = table.In(table.Alice, ZoneType.Battlefield, Bears);
        foreach (var zone in new[] { ZoneType.Exile, ZoneType.Hand })
            live.Game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == creature && move.ToZone == ZoneType.Graveyard, (move, _) => move with { ToZone = zone }));
        Task? leaving = null;
        table.CancelPrompt = prompt =>
        {
            if (creature.Zone != ZoneType.Battlefield || !prompt.ExpectedKinds.Contains(nameof(ChooseModeCommand))) return false;
            Assert.Equal(table.Alice.Id, prompt.PlayerId);
            Assert.True(live.LiveStack.IsEmpty);
            leaving ??= live.ConcedeAsync(payerLeaves ? table.Alice.Id : live.Seats[3].Id);
            return payerLeaves;
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)))
            .WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.NotNull(leaving);
        await leaving.WaitAsync(HangGuard.Bound);
        Assert.True(live.LiveStack.IsEmpty);
        if (!payerLeaves) Assert.Equal(ZoneType.Battlefield, creature.Zone);
    }

    private static bool IsSacrificeChoice(PromptDto prompt) =>
        prompt.ChoiceView is not null && prompt.Label?.Contains("sacrifice", StringComparison.OrdinalIgnoreCase) == true;

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
}
