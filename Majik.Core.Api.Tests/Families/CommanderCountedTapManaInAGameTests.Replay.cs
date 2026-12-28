using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CommanderCountedTapManaInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheChoiceRechecksABorrowedCommanderWhenItsOwnerConcedes(bool duringChoice)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Chair]), new(), new(),
            new Seat(Battlefield: ["Serra Angel"]));
        using var facade = table.Facade;
        var owner = facade.Seats[3];
        var commander = (Permanent)owner.Zones.Battlefield.CardsView.Single(c => c.Name == "Serra Angel");
        var engine = table.Alice.Game!;
        engine.Commanders.Designate(commander, owner, cards: null);
        engine.Services.Effects.Register(ControlEffects.Gain(commander, table.Alice));
        var source = (Permanent)table.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == Chair);

        Task? departure = null;
        var asked = 0;
        table.CancelPrompt = prompt =>
        {
            if (!duringChoice || departure is not null
                || prompt.Label?.StartsWith("Choose a mana ability", StringComparison.Ordinal) != true)
                return false;
            asked++;
            departure = facade.ConcedeAsync(owner.Id);
            return true;
        };
        table.ChoiceAnswer = prompt =>
        {
            if (prompt.Label?.StartsWith("Choose a mana ability", StringComparison.Ordinal) != true) return null;
            asked++;
            Assert.True(owner.HasLost);
            Assert.DoesNotContain(prompt.ChoiceOptions!, option => option.Label.EndsWith("{U}{U}{U}{U}{U}", StringComparison.Ordinal));
            var fixedMode = Assert.Single(prompt.ChoiceOptions!,
                option => option.Label.EndsWith("add {U}{U}{U}", StringComparison.Ordinal));
            return new ChoiceCommand(prompt.ChoiceView!.Kind, [fixedMode.Id]);
        };
        var sent = false;
        int? mana = null;
        await table.RunAsync(prompt =>
        {
            if (prompt.PlayerId != table.Alice.Id || facade.CurrentPhase != StepStateType.PostCombatMain) return null;
            if (!duringChoice && departure is null)
            {
                departure = facade.ConcedeAsync(owner.Id);
                return null;
            }
            if (!duringChoice && !owner.HasLost) return null;
            if (sent)
            {
                mana ??= table.Alice.ManaPool.Blue;
                return null;
            }
            sent = true;
            return new ActivateManaAbilityCommand(source.InstanceId, "U");
        }, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(owner.HasLost);
        Assert.Equal(duringChoice ? 2 : 0, asked);
        Assert.Equal(3, mana);
        Assert.True(source.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheClientManaChoiceReplaysAndCanBeAnsweredDifferently(int seats)
    {
        const int seed = 49;
        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var start = new Seat(Hand: ["Wind Drake", "Air Elemental"], Battlefield: [Chair, "Serra Angel"]);
            var facade = (seats == 2 ? LiveTable.Create(start, new())
                : LiveTable.Create(start, new(), new(), new())).Facade;
            var commander = (Card)facade.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == "Serra Angel");
            facade.Alice.Game!.Commanders.Designate(commander, facade.Alice, cards: null);
            return facade;
        }

        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed)).WaitAsync(HangGuard.Bound);
        var priority = await Next(prompts.Reader);
        while (live.CurrentPhase != StepStateType.PreCombatMain || priority.PlayerId != live.Alice.Id
            || priority.LegalActions is null)
        {
            await Answer(live, priority, SnapshotReplayTests.NextCommand(live, priority));
            priority = await Next(prompts.Reader);
        }

        await Answer(live, priority, new ActivateManaAbilityCommand(ChairOf(live).InstanceId, "U"));
        var choice = await Next(prompts.Reader);
        var position = FingerprintOf(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var fixedResult = await Replay(useCounted: false);
        Assert.Equal(position, FingerprintOf(live));
        Assert.False(ChairOf(live).IsTapped);
        var countedResult = await Replay(useCounted: true);
        Assert.Equal(position, FingerprintOf(live));
        Assert.NotEqual(fixedResult, countedResult);
        Assert.Equal(countedResult, await Finish(live, choice, prompts.Reader, useCounted: true));

        async Task<(string Position, string Mana)> Replay(bool useCounted)
        {
            var repeated = Channel.CreateUnbounded<PromptDto>();
            using var restored = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p =>
                {
                    if (p.Label?.StartsWith("Choose a mana ability", StringComparison.Ordinal) == true)
                        repeated.Writer.TryWrite(p);
                })).WaitAsync(HangGuard.Bound);
            var offered = await Next(repeated.Reader);
            using var resume = restored.SubscribePrompts(p => repeated.Writer.TryWrite(p));
            Assert.Equal(position, FingerprintOf(restored));
            return await Finish(restored, offered, repeated.Reader, useCounted);
        }

        static async Task<(string Position, string Mana)> Finish(GameFacade game, PromptDto choice,
            ChannelReader<PromptDto> reader, bool useCounted)
        {
            var options = choice.ChoiceOptions!;
            Assert.Equal(new[] { "{U}{U}{U}", "{U}{U}{U}{U}{U}" },
                options.Select(o => o.Label[(o.Label.LastIndexOf("add ", StringComparison.Ordinal) + 4)..]));
            var made = new List<string>();
            game.Alice.Game!.Services.EventBus.Subscribe<ManaAbilityActivatedEvent>(e =>
                made.Add(e.ManaGenerated.ToBraceString()));
            var expected = useCounted ? 5 : 3;
            await Answer(game, choice, new ChoiceCommand(choice.ChoiceView!.Kind, [options[useCounted ? 1 : 0].Id]));
            var next = await Next(reader);
            Assert.Equal(game.Alice.Id, next.PlayerId);
            Assert.NotNull(next.LegalActions);
            Assert.Equal(expected, game.Alice.ManaPool.Blue);
            Assert.True(game.LiveStack.IsEmpty);
            Assert.True(ChairOf(game).IsTapped);

            var spell = game.Alice.Zones.Hand.CardsView.Single(c => c.Name == (useCounted ? "Air Elemental" : "Wind Drake"));
            await Answer(game, next, LiveTable.Cast(spell));
            next = await Next(reader);
            while (next.ManaPayment is not null || !game.LiveStack.IsEmpty)
            {
                await Answer(game, next, SnapshotReplayTests.NextCommand(game, next));
                next = await Next(reader);
            }
            Assert.Contains(spell, game.Alice.Zones.Battlefield.CardsView);
            Assert.True(game.Alice.ManaPool.IsEmpty);
            return (FingerprintOf(game), Assert.Single(made));
        }

        static Permanent ChairOf(GameFacade game) =>
            (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == Chair);

        static string FingerprintOf(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

        static Task<PromptDto> Next(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static Task Answer(GameFacade game, PromptDto prompt, GameCommand command) =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
    }
}
