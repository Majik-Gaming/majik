using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "plays and restores one captured-damage ability")]
public sealed class EventAmountSaveReplayTests
{
    private const string Dragon = "Mordant Dragon";
    private const string Victim = "Grizzly Bears";

    private static LiveTable Position() =>
        LiveTable.Create(new Seat(Battlefield: [Dragon]), new Seat(Battlefield: [Victim]));

    [Fact]
    public async Task ACombatHitKeepsItsAmountOnTheStackAndAtItsQuestionAfterReplay()
    {
        var table = Position();
        using var original = table.Facade;
        var dragon = table.In(table.Alice, ZoneType.Battlefield, Dragon);
        table.AttackAnswer = prompt => prompt.PlayerId == table.Alice.Id
            ? new DeclareAttackersCommand([new(dragon.InstanceId, table.Bob.Id)]) : null;
        GameSnapshot? stack = null;
        GameSnapshot? choice = null;
        table.Observe = prompt =>
        {
            if (original.CurrentPhase != StepStateType.CombatDamage) return;
            if (original.LiveStack.Top is TriggeredAbility { TriggeringAmount: 5 }
                && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                stack ??= original.SaveSnapshot();
            if (Question(prompt).Contains("deal 5 damage", StringComparison.Ordinal))
                choice ??= original.SaveSnapshot();
        };
        await table.RunAsync(_ => null, maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.NotNull(stack);
        Assert.NotNull(choice);

        await Resume(stack, pendingChoice: false, answer: true);
        await Resume(choice, pendingChoice: true, answer: true);
        await Resume(choice, pendingChoice: true, answer: false);
    }

    private static string Question(PromptDto prompt) => prompt.YesNoView?.Question ?? prompt.Label ?? "";

    private static async Task Resume(GameSnapshot snapshot, bool pendingChoice, bool answer)
    {
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        IDisposable? subscription = null;
        using var restored = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            facade => subscription = facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        using var watch = subscription;
        var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var replayed)) next = replayed;
        if (!pendingChoice)
        {
            Assert.Equal(5, Assert.IsType<TriggeredAbility>(restored.LiveStack.Top).TriggeringAmount);
            while (next.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
            {
                await restored.SubmitAsync(new PassPriorityCommand { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
                next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            }
        }
        Assert.Contains("deal 5 damage", Question(next), StringComparison.Ordinal);
        GameCommand decision = next.ExpectedKinds.Contains(nameof(ChooseYesNoCommand))
            ? new ChooseYesNoCommand(answer) : new ChoiceCommand("YesNo", [], YesNo: answer);
        await restored.SubmitAsync(decision with { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        Assert.Equal(15, restored.Bob.LifeTotal);
        Assert.Equal(answer, restored.Bob.Zones.Graveyard.CardsView.Any(card => card.Name == Victim));
        Assert.Equal(!answer, restored.Bob.Zones.Battlefield.CardsView.Any(card => card.Name == Victim));
    }
}
