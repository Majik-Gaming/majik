using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 508.6 — a saved game holds the turn's attacked opponents once it is restored.</summary>
public sealed class OpponentsAttackedReplayTests
{
    private static GameFacade Table() => LiveTable.Create(
        new Seat(Battlefield: ["Grizzly Bears", "Grizzly Bears"]), new Seat(), new Seat()).Facade;

    [Fact]
    public async Task ARestoredGameCountsTheOpponentsAttackedThisTurn()
    {
        using var original = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(5)).WaitAsync(HangGuard.Bound);

        while (original.CurrentPhase != StepStateType.PostCombatMain)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (original.CurrentPhase == StepStateType.PostCombatMain) break;
            var bears = original.Alice.Zones.Battlefield.GetCards().Where(c => ((Card)c).PrintedName == "Grizzly Bears").ToList();
            GameCommand command = prompt.ExpectedKinds[0] switch
            {
                nameof(MulliganCommand) => new MulliganCommand(true),
                nameof(DeclareAttackersCommand) => new DeclareAttackersCommand(
                [
                    new AttackerDeclarationDto(bears[0].InstanceId, original.Bob.Id),
                    new AttackerDeclarationDto(bears[1].InstanceId, original.Seats[2].Id),
                ]),
                nameof(DeclareBlockersCommand) => new DeclareBlockersCommand([]),
                _ => new PassPriorityCommand(),
            };
            await original.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        Assert.Equal(2, original.Game.Services.TurnState.OpponentsAttackedThisTurnBy(original.Alice));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        using var restored = await GameFacade.FromSnapshot(saved, Table).WaitAsync(HangGuard.Bound);
        Assert.Equal(StepStateType.PostCombatMain, restored.CurrentPhase);
        Assert.Equal(2, restored.Game.Services.TurnState.OpponentsAttackedThisTurnBy(restored.Alice));
        Assert.Equal(0, restored.Game.Services.TurnState.OpponentsAttackedThisTurnBy(restored.Bob));
    }
}
