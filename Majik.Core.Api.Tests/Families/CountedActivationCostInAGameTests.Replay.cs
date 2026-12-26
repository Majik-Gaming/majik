using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using EngineGame = Majik.Core.Game.Game;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedActivationCostInAGameTests
{
    [Fact]
    public async Task NestedForksPriceTheirOwnBattlefields()
    {
        using var game = Position(4);
        var source = Put(game, Logbook);
        for (var i = 0; i < 2; i++) Put(game, "Ornithopter");
        var last = Put(game, "Ornithopter");
        game.AddMana(game.Alice, "2U");
        var fork = Fork(game.Game, 82);
        var forkAlice = fork.State.PlayerFor(game.Alice);
        var nested = Fork(fork.Game, 83);
        var nestedAlice = nested.State.PlayerFor(forkAlice);
        var nestedSource = (Permanent)nested.State.CardMap[source.InstanceId];
        using (nested.Driver.Open())
        {
            nested.Game.Services.Zones.MoveCardTo(nested.State.CardMap[last.InstanceId], ZoneType.Exile);
            var ability = Ability(nestedSource);
            Assert.False(await nested.Driver.ActAsync(nestedAlice, new PriorityAction.ActivateAbility(ability, [])));
        }

        var forkSource = (Permanent)fork.State.CardMap[source.InstanceId];
        using (fork.Driver.Open())
        {
            Assert.True(await fork.Driver.ActAsync(forkAlice, new PriorityAction.ActivateAbility(Ability(forkSource), [])));
            await fork.Driver.PriorityRoundAsync();
        }

        Assert.True(forkSource.IsTapped);
        Assert.Equal(1, forkAlice.Zones.Hand.Count);
        Assert.Equal(0, forkAlice.ManaPool.Total);
        Assert.False(nestedSource.IsTapped);
        Assert.False(source.IsTapped);
        Assert.Equal(3, game.Alice.ManaPool.Total);
        Assert.Equal(ZoneType.Battlefield, last.Zone);
    }

    [Fact]
    public async Task AReplayAtTheManaPromptRetainsThePriceAndDrawsTheSameCard()
    {
        const int seed = 82;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = WirePosition();
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Logbook);
        GameSnapshot? saved = null;
        string? after = null;
        table.Observe = prompt =>
        {
            if (saved is null && prompt.ManaPayment is { SourceName: Logbook } mana)
            {
                Assert.Equal("{2}{U}", mana.TotalCost);
                saved = facade.SaveSnapshot();
            }
            if (saved is not null && source.IsTapped && facade.LiveStack.Count == 0 && after is null)
                after = StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)), maxTurns: 2);
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(after);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => WirePosition().Facade,
            game => game.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var prompt = await NextPrompt();
        Assert.Equal("{2}{U}", prompt.ManaPayment?.TotalCost);
        await restored.SubmitAsync(new ChooseManaCommand([]) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        for (var pass = 0; pass < restored.Seats.Count * 2; pass++)
        {
            prompt = await NextPrompt();
            if (restored.LiveStack.Count == 0)
            {
                Assert.Equal(after, StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount));
                return;
            }
            await restored.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        Assert.Fail("The replay did not resolve its activation in two rounds of priority.");

        async Task<PromptDto> NextPrompt()
        {
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (prompts.Reader.TryRead(out var later)) next = later;
            return next;
        }
    }

    [Fact]
    public async Task DepartingAtPaymentLeavesNoDrawOrActivation()
    {
        var table = WirePosition();
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Logbook);
        var asked = false;
        table.Observe = p =>
        {
            if (p.ManaPayment?.SourceCardId != source.InstanceId) return;
            asked = true;
            _ = facade.Game.ConcedeWhenNextChecked(table.Alice);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)));
        Assert.True(asked);
        Assert.True(table.Alice.HasLost);
        Assert.Equal(0, table.StackCount);
        Assert.False(source.IsTapped);
    }

    private static SandboxGame Fork(EngineGame game, int seed) => SandboxGame.From(game.Players, new GameRandom(seed),
        _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);

    private static LiveTable WirePosition()
    {
        var table = LiveTable.Create(
            new Seat(Battlefield: [Logbook, "Ornithopter", "Ornithopter", "Ornithopter", "Wastes", "Wastes", "Island"]),
            new Seat(), new Seat(), new Seat());
        table.KeepOpeningHands = true;
        return table;
    }
}
