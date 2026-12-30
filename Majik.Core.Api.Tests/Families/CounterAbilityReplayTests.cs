using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.CounterAbilityInAGameTests;

namespace Majik.Core.Api.Tests.Families;

public sealed class CounterAbilityReplayTests
{
    private const int Seed = 352985395;

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AnActivationTargetPromptSurvivesSavingAndReplay(int seats, bool useActivation)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats, useActivation);
        var prompts = Prompts();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var pending = await OpenTarget(live, prompts);
        var candidates = Choices(live, pending);
        var chosen = candidates.Single(choice => choice.ControllerId == live.Bob.Id).Id;
        var other = candidates.Single(choice => choice.ControllerId == live.Seats[^1].Id).Id;
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var expected = await Finish(live, prompts, pending, chosen, useActivation);
        Assert.Equal(5, Power(live, 1));
        Assert.Equal(6, Power(live, seats - 1));

        foreach (var answer in new[] { chosen, other })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var repeated = Prompts();
            using var replay = await GameFacade.FromSnapshot(save, () => Position(seats, useActivation),
                game => game.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var restored = await Latest(repeated);
            Assert.Equal(candidates, Choices(replay, restored));
            var actual = await Finish(replay, repeated, restored, answer, useActivation);
            if (answer == chosen) Assert.Equal(expected, actual);
            else
            {
                Assert.Equal(6, Power(replay, 1));
                Assert.Equal(5, Power(replay, seats - 1));
            }
        }
    }

    [Fact]
    public async Task ATriggerTargetPromptCanBeForkedWithoutConsumingTheLiveEntries()
    {
        using var live = Table(4);
        var foe = live.Players[^1];
        var (_, first) = await CounterAbilityGame.Draw(live, live.Bob);
        var (_, second) = await CounterAbilityGame.Draw(live, foe);
        SandboxGame? duringChoice = null;
        var script = live.Script(live.Alice);
        script.OtherTargets = request =>
        {
            if (request.Description != "target activated or triggered ability") return [live.Alice];
            Assert.Equal(new object[] { first, second }, request.LegalCandidates);
            duringChoice = Fork(live.Game);
            return [first];
        };
        await CastEpiphany(live, [CounterAbilityMode, DrawMode]);

        var fork = Assert.IsType<SandboxGame>(duringChoice);
        var nested = Fork(fork.Game);
        foreach (var copy in new[] { fork, nested })
        {
            Assert.True(copy.State.IsComplete, string.Join(", ", copy.State.StackCopyIssues));
            Assert.Equal(new[] { first.Id, second.Id }, copy.State.Stack!.OnStackEntryIds());
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            Assert.Equal(1, copy.State.Players[1].Zones.Hand.Count);
            Assert.Equal(1, copy.State.Players[^1].Zones.Hand.Count);
        }

        Assert.Equal(0, live.Bob.Zones.Hand.Count);
        Assert.Equal(0, foe.Zones.Hand.Count);
        await live.ResolveAsync();
        Assert.Equal(0, live.Bob.Zones.Hand.Count);
        Assert.Equal(1, foe.Zones.Hand.Count);
        Assert.Equal(1, live.Alice.Zones.Hand.Count);

        static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(Seed),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
            EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task ConcedingRetiresTheAbilityIdFromAnOpenTargetPrompt()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var game = Position(4);
        var prompts = Prompts();
        using var sub = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var pending = await OpenTarget(game, prompts);
        var before = Choices(game, pending);
        var stale = before.Single(choice => choice.ControllerId == game.Bob.Id).Id;

        await game.ConcedeAsync(game.Bob.Id).WaitAsync(HangGuard.Bound);
        var current = await Latest(prompts);
        var surviving = Assert.Single(Choices(game, current));
        Assert.NotEqual(stale, surviving.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => game.SubmitAsync(
            new ChooseTargetsCommand([stale]) { PlayerId = game.Alice.Id }).WaitAsync(HangGuard.Bound));

        await Finish(game, prompts, current, surviving.Id);
        Assert.Equal(5, Power(game, 3));
    }

    private const string Guildmage = "Azorius Guildmage";

    private static GameFacade Position(int seats, bool useActivation = false)
    {
        var islands = Enumerable.Repeat("Island", 6);
        var alice = useActivation ? new Seat(Battlefield: [Guildmage, .. islands])
            : new Seat(Hand: [Epiphany], Battlefield: [.. islands]);
        var rival = new Seat(Battlefield: [CounterAbilityGame.PumpSource, "Mountain"]);
        return (seats == 3 ? LiveTable.Create(alice, rival, rival) : LiveTable.Create(alice, rival, new Seat(), rival)).Facade;
    }

    private static async Task<PromptDto> OpenTarget(GameFacade game, Channel<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var epiphany = game.Alice.Zones.Hand.CardsView.SingleOrDefault(card => card.Name == Epiphany);
        var counter = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().SingleOrDefault(card => card.Name == Guildmage)
            ?.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Definition is ActivatedAbilityDef { Effect: EffectDef.CounterSpell });
        var activated = new HashSet<Guid>();
        var pending = await Next(prompts);
        while (pending.StackCandidates is null)
        {
            GameCommand answer;
            if (pending.ModeOptions is { Count: 5 } modes)
            {
                Assert.False(modes[CounterSpellMode].IsChoosable);
                Assert.True(modes[CounterAbilityMode].IsChoosable);
                Assert.True(modes[DrawMode].IsChoosable);
                answer = new ChoiceCommand(pending.ChoiceView!.Kind,
                    [pending.ChoiceOptions![CounterAbilityMode].Id, pending.ChoiceOptions[DrawMode].Id]);
            }
            else if (pending.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                answer = new ChooseManaCommand([]);
            else if (pending.PlayerId != game.Alice.Id && !activated.Contains(pending.PlayerId)
                && pending.LegalActions?.ActivatableAbilities.FirstOrDefault(ability =>
                    game.Seats.Single(seat => seat.Id == pending.PlayerId).Zones.Battlefield.CardsView.Any(card =>
                        card.Name == CounterAbilityGame.PumpSource && card.InstanceId == ability.PermanentInstanceId)) is { } ability)
            {
                activated.Add(pending.PlayerId);
                answer = new ActivateAbilityCommand(ability.PermanentInstanceId, ability.AbilityId);
            }
            else if (pending.PlayerId == game.Alice.Id && game.LiveStack.Count == 2 && counter is not null
                && pending.LegalActions?.ActivatableAbilities.FirstOrDefault(ability => ability.AbilityId == counter.Id) is { } option)
                answer = new ActivateAbilityCommand(option.PermanentInstanceId, option.AbilityId);
            else if (pending.PlayerId == game.Alice.Id && game.LiveStack.Count == 2 && epiphany is not null
                && pending.LegalActions?.CastOptions?.FirstOrDefault(cast => cast.CardInstanceId == epiphany.InstanceId) is { } cast)
                answer = new CastSpellCommand(cast.CardInstanceId, [], null, null, cast.Id);
            else answer = SnapshotReplayTests.NextCommand(game, pending);

            await Submit(game, pending, answer);
            pending = await Next(prompts);
        }
        Assert.Equal(2, Choices(game, pending).Length);
        return pending;
    }

    private static StackCandidateDto[] Choices(GameFacade game, PromptDto prompt)
    {
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        var choices = Assert.IsAssignableFrom<IReadOnlyList<StackCandidateDto>>(prompt.StackCandidates).ToArray();
        Assert.All(choices, choice => Assert.Equal("ActivatedAbility", choice.Kind));
        Assert.Equal(game.GetState().Stack.Where(entry => entry.Kind == "ActivatedAbility").Select(entry => entry.Id),
            choices.Select(choice => choice.Id));
        return choices;
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto pending, Guid target,
        bool useActivation = false)
    {
        await Submit(game, pending, new ChooseTargetsCommand([target]));
        while (true)
        {
            pending = await Next(prompts);
            if (game.LiveStack.IsEmpty && (useActivation || game.Alice.Zones.Graveyard.CardsView.Any(card => card.Name == Epiphany)))
                return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

            GameCommand answer = pending.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : pending.PlayerCandidates is not null ? new ChooseTargetsCommand([game.Alice.Id])
                : SnapshotReplayTests.NextCommand(game, pending);
            await Submit(game, pending, answer);
        }
    }

    private static int Power(GameFacade game, int seat) => game.Seats[seat].Zones.Battlefield.CardsView
        .OfType<Permanent>().Single(card => card.Name == CounterAbilityGame.PumpSource).GetEffectivePower();

    private static Channel<PromptDto> Prompts() => Channel.CreateUnbounded<PromptDto>();

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Latest(Channel<PromptDto> prompts)
    {
        var prompt = await Next(prompts);
        while (prompts.Reader.TryRead(out var newer)) prompt = newer;
        return prompt;
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand answer) =>
        game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
