using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SourceAndTurnGames
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavingAtAnUntapChoiceReplaysItsEventAndState(bool accept)
    {
        const int seed = 935;
        const string name = "Cinder Pyromancer";
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        var activated = false;
        var cast = false;
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var question = await Next(prompts);
        while (!IsUntap(question))
        {
            GameCommand command;
            if (!activated && question.PlayerId == table.Alice.Id && question.LegalActions?.ActivatableAbilities
                    .FirstOrDefault(ability => ability.PermanentInstanceId == source.InstanceId) is { } ability)
            {
                command = new ActivateAbilityCommand(source.InstanceId, ability.AbilityId);
                activated = true;
            }
            else if (activated && !cast && question.PlayerId == table.Alice.Id
                && question.LegalActions?.CastableCardIds.Contains(shock.InstanceId) == true)
            {
                command = LiveTable.Cast(shock);
                cast = true;
            }
            else if (question.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) command = new ChooseTargetsCommand([table.Bob.Id]);
            else if (question.ExpectedKinds.Contains(nameof(ChooseManaCommand))) command = new ChooseManaCommand([]);
            else command = SnapshotReplayTests.NextCommand(live, question);
            await Submit(live, question, command);
            question = await Next(prompts);
        }
        Assert.True(source.IsTapped);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var after = await Finish(live, prompts, question);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(
            saved, () => Position().Facade, f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var newer)) restored = newer;
        Assert.True(IsUntap(restored));
        Assert.Equal(question.PlayerId, restored.PlayerId);
        Assert.Equal(question.YesNoView, restored.YesNoView);
        Assert.Equal(after, await Finish(replay, repeated, restored));

        async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto prompt)
        {
            var untaps = new List<PermanentUntappedEvent>();
            game.EventBus.Subscribe<PermanentUntappedEvent>(untaps.Add);
            await Submit(game, prompt, new ChooseYesNoCommand(accept));
            Assert.Contains(nameof(PassPriorityCommand), (await Next(queue)).ExpectedKinds);
            Assert.Equal(accept ? 1 : 0, untaps.Count);
            var pyromancer = Assert.IsAssignableFrom<Permanent>(game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == name));
            Assert.Equal(!accept, pyromancer.IsTapped);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        static bool IsUntap(PromptDto prompt) => prompt.YesNoView?.Question.Contains("untap this creature", StringComparison.Ordinal) == true;
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Shock"], Battlefield: [name, "Mountain"]), new Seat(), new Seat(), new Seat());
    }
}
