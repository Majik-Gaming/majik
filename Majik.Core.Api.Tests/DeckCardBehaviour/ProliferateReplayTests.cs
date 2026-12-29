using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class ProliferateReplayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoringProliferateOnTheStackOrAtItsChoiceKeepsItsOutcome(bool atChoice)
    {
        const int seed = 34119;
        const string name = "Karn's Bastion";
        GameFacade Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: [name, "Wastes", "Island", "Forest", "Swamp"]),
                new Seat(), new Seat(), new Seat());
            table.Bob.AddPoisonCounters(1);
            table.Alice.GainEnergy(1);
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));

        var source = (Permanent)live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == name);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var used = false;
        var liveChoice = await Read(prompts);
        while (atChoice ? !IsProliferate(liveChoice) : live.LiveStack.Top is not ActivatedAbility || liveChoice.LegalActions is null)
        {
            GameCommand command;
            if (!used && liveChoice.PlayerId == live.Alice.Id
                && liveChoice.LegalActions?.ActivatableAbilities.Any(offer => offer.PermanentInstanceId == source.InstanceId
                    && offer.AbilityId == ability.Id) == true)
            {
                used = true;
                command = new ActivateAbilityCommand(source.InstanceId, ability.Id);
            }
            else if (liveChoice.ExpectedKinds.Contains(nameof(ChooseManaCommand))) command = new ChooseManaCommand([]);
            else command = SnapshotReplayTests.NextCommand(live, liveChoice);
            await live.SubmitAsync(command with { PlayerId = liveChoice.PlayerId }).WaitAsync(HangGuard.Bound);
            liveChoice = await Read(prompts);
        }

        var recorded = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(recorded, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => restoredPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restoredChoice = await Read(restoredPrompts);
        while (restoredPrompts.Reader.TryRead(out var later)) restoredChoice = later;

        Assert.Equal(liveChoice.PlayerId, restoredChoice.PlayerId);
        Assert.Equal(liveChoice.ExpectedKinds, restoredChoice.ExpectedKinds);
        Assert.Equal(Fingerprint(live), Fingerprint(restored));

        liveChoice = await ReachChoice(live, prompts, liveChoice);
        restoredChoice = await ReachChoice(restored, restoredPrompts, restoredChoice);
        Assert.Equal(liveChoice.ChoiceOptions!.Select(option => option.Id), restoredChoice.ChoiceOptions!.Select(option => option.Id));
        Assert.Equal(0, restoredChoice.ChoiceView!.Min);
        Assert.Equal(Fingerprint(live), Fingerprint(restored));

        await Answer(live, liveChoice);
        await Answer(restored, restoredChoice);
        Assert.False(IsProliferate(await Read(prompts)));
        Assert.False(IsProliferate(await Read(restoredPrompts)));
        Assert.Equal(2, restored.Bob.PoisonCounters);
        Assert.Equal(1, restored.Alice.EnergyCounters);
        Assert.Equal(Fingerprint(live), Fingerprint(restored));

        static Task Answer(GameFacade facade, PromptDto prompt) =>
            facade.SubmitAsync(new ChoiceCommand(prompt.ChoiceView!.Kind, [facade.Bob.Id]) { PlayerId = prompt.PlayerId })
                .WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> ReachChoice(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            while (!IsProliferate(prompt))
            {
                await facade.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(queue);
            }
            return prompt;
        }
    }

    private static bool IsProliferate(PromptDto prompt) =>
        prompt.Label?.StartsWith("Proliferate", StringComparison.Ordinal) == true && prompt.ChoiceView?.Kind == "PickN";

    private static Task<PromptDto> Read(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
