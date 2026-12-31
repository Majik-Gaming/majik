using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TimedTopPlayReplayTests
{
    [Fact]
    public async Task TheSameSavedExileChoiceCanGrantEitherCard()
    {
        const int seed = 6512;
        const string desk = "Mishra's Research Desk";
        const string label = "Choose a card you may play until the end of your next turn";
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = Assert.IsAssignableFrom<Card>(Assert.Single(live.Alice.Zones.Battlefield.CardsView, card => card.Name == desk));
        var ability = source.Abilities.OfType<ActivatedAbility>().First();
        GameSnapshot? saved = null;
        Guid first = default;
        Guid second = default;
        table.RevealAnswer = prompt =>
        {
            Assert.Equal(label, prompt.Label);
            var eligible = prompt.RevealView!.EligibleInstanceIds.Order().ToArray();
            Assert.Equal(2, eligible.Length);
            first = eligible[0];
            second = eligible[1];
            saved = live.SaveSnapshot();
            return new ChooseFromRevealedCommand(first);
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, ability.Id)), maxTurns: 1);
        Assert.Empty(table.Problems);
        Check(live, first, second);
        Assert.Contains(table.Prompts, prompt => prompt.LegalActions?.PlayableLandIds.Contains(first) == true);
        Assert.DoesNotContain(table.Prompts, prompt => prompt.LegalActions?.PlayableLandIds.Contains(second) == true);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(Assert.IsType<GameSnapshot>(saved)))!;
        await ReplayPick(first, second);
        await ReplayPick(second, first);
        Check(live, first, second);

        async Task ReplayPick(Guid allowed, Guid refused)
        {
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
                game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            using var timeout = new CancellationTokenSource(HangGuard.Bound);
            PromptDto choice;
            do
            {
                choice = await prompts.Reader.ReadAsync(timeout.Token);
            } while (!choice.ExpectedKinds.Contains(nameof(ChooseFromRevealedCommand)));

            Assert.Equal(label, choice.Label);
            Assert.Equal(new[] { first, second }, choice.RevealView!.EligibleInstanceIds.Order());
            await replay.SubmitAsync(new ChooseFromRevealedCommand(allowed) { PlayerId = choice.PlayerId })
                .WaitAsync(HangGuard.Bound);
            var legal = (await prompts.Reader.ReadAsync(timeout.Token)).LegalActions;
            Assert.NotNull(legal);
            Assert.Contains(allowed, legal.PlayableLandIds);
            Assert.DoesNotContain(refused, legal.PlayableLandIds);
            Check(replay, allowed, refused);
        }

        static LiveTable Position()
        {
            var game = LiveTable.Create(
                new Seat(Battlefield: [desk, "Wastes"], Library: [.. Enumerable.Repeat("Forest", 10)]),
                new Seat(), new Seat(), new Seat());
            game.Seed = seed;
            game.KeepOpeningHands = true;
            return game;
        }

        static void Check(GameFacade game, Guid allowed, Guid refused)
        {
            var exiled = game.Alice.Zones.Exile.CardsView.Cast<Card>().ToDictionary(card => card.InstanceId);
            Assert.Same(game.Alice, exiled[allowed].RuntimeExileLandPlayAllowedPlayer);
            Assert.Null(exiled[refused].RuntimeExileLandPlayAllowedPlayer);
        }
    }
}
