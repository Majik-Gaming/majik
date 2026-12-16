using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RenownLinesInAGameTests
{
    private const int ReplaySeed = 6452;

    [Fact]
    public async Task AGameForkRestoresTheStackedFiringAndKeepsTheDesignationInLaterCopies()
    {
        using var game = NewGame();
        var knight = (Permanent)game.Place(game.Alice, Knight);
        var forkChecked = false;
        game.Services.Effects.Register(AbilityEffects.Grant(knight, "Double strike"));
        AtDamage(game, () =>
        {
            // Leave the live priority loop at the first strike response while the sandbox takes its own.
            var trigger = Firings(game).Should().ContainSingle().Which;
            var fork = SandboxGame.From(game.Players, new GameRandom(ReplaySeed), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Context().TurnState, game.Services.Cards);
            Task.Run(async () =>
            {
                fork.State.IsComplete.Should().BeTrue();
                var forkKnight = (Permanent)fork.State.CopyOf(knight);
                var forkTrigger = Assert.IsType<TriggeredAbility>(fork.Game.Services.Stack.Top);
                (forkTrigger.Id, forkTrigger.SourceObject, forkTrigger.KeywordValue)
                    .Should().Be((trigger.Id, trigger.SourceObject, 1));
                forkKnight.IsRenowned.Should().BeFalse();

                using (fork.Driver.Open())
                {
                    var active = fork.State.PlayerFor(game.Alice);
                    fork.Driver.SetPosition(active, 1, StepStateType.CombatDamage);
                    await fork.Driver.PriorityRoundAsync();
                }

                forkKnight.IsRenowned.Should().BeTrue();
                Counters(forkKnight).Should().Be(1);
                var later = SandboxGame.From(fork.Game.Players, new GameRandom(ReplaySeed), _ => new ScriptedAgent { PlainAnswers = true });
                ((Permanent)later.State.CopyOf(forkKnight)).IsRenowned.Should().BeTrue();
            }).GetAwaiter().GetResult();
            knight.IsRenowned.Should().BeFalse();
            Counters(knight).Should().Be(0);
            forkChecked = true;
        });

        await KeywordLines.Fight(game, game.Alice, [knight]);
        forkChecked.Should().BeTrue();
        knight.IsRenowned.Should().BeTrue();
    }

    [Fact]
    public async Task FirstStrikePriorityReplaysTheFiringAndCanBranchByCounteringIt()
    {
        using var live = ReplayPosition();
        var wireEvents = new List<string>();
        using var events = live.Subscribe(e => wireEvents.Add(e.Type));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(ReplaySeed));
        var knight = Find(live.Alice, Knight);
        var attack = await Until(live, prompts.Reader, prompt => prompt.AttackOptions is not null);
        await Submit(live, attack, new DeclareAttackersCommand([new(knight.InstanceId, live.Bob.Id)]));
        var block = await Until(live, prompts.Reader, prompt => prompt.BlockOptions is not null);
        var blocker = Find(live.Bob, "Grizzly Bears");
        var request = new BlockRequest(live.Bob, [knight], [blocker], live.Game.Services.Effects);
        var context = new GameContext(live.Bob, live.Seats, live.Alice, live.Game.TurnNumber, StepStateType.DeclareBlockers,
            live.LiveStack).Declaring(request);
        var bot = BotSeat.Create(live.Bob, "Renown proof", seed: ReplaySeed);
        var firstBlocks = await bot.DeclareBlockersAsync(context, request.Attackers, request.Eligible);
        Assert.Null(request.Check(firstBlocks));
        var sameSeed = BotSeat.Create(live.Bob, "Renown proof", seed: ReplaySeed);
        (await sameSeed.DeclareBlockersAsync(context, request.Attackers, request.Eligible)).Blockers
            .Should().Equal(firstBlocks.Blockers);
        await Submit(live, block, new DeclareBlockersCommand([]));

        var pending = await Until(live, prompts.Reader, prompt => IsFirstStrikePriority(live, prompt));
        knight.IsRenowned.Should().BeFalse();
        var trigger = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        var sourceObject = trigger.SourceObject;
        var identity = live.LiveStack.TopEntryId;
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var before = Fingerprint(live);

        await Finish(live, prompts.Reader, pending, counterFirst: false);

        foreach (var counterFirst in new[] { false, true })
        {
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, ReplayPosition,
                onFacadeCreated: facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)))
                .WaitAsync(HangGuard.Bound);
            var offer = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (replayPrompts.Reader.TryRead(out var newer)) offer = newer;
            IsFirstStrikePriority(replay, offer).Should().BeTrue();
            var restored = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            (restored.SourceObject, replay.LiveStack.TopEntryId).Should().Be((sourceObject, identity));
            Fingerprint(replay).Should().Be(before);
            Find(replay.Alice, Knight).IsRenowned.Should().BeFalse();

            await Finish(replay, replayPrompts.Reader, offer, counterFirst);
            if (!counterFirst) Fingerprint(replay).Should().Be(Fingerprint(live));
        }
        wireEvents.Should().NotContain(nameof(Majik.Core.Domain.DomainEvents.BecameRenownedEvent));
        live.Bob.LifeTotal.Should().Be(13);
        knight.IsRenowned.Should().BeTrue();
    }

    private static async Task Finish(GameFacade facade, ChannelReader<PromptDto> prompts, PromptDto priority, bool counterFirst)
    {
        if (counterFirst)
        {
            var counter = facade.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Tale's End");
            var triggerId = facade.LiveStack.TopEntryId!.Value;
            await Submit(facade, priority, LiveTable.Cast(counter));
            var target = await Until(facade, prompts, prompt => prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
            await Submit(facade, target, new ChooseTargetsCommand([triggerId]));
        }
        else
            await Submit(facade, priority, new PassPriorityCommand());

        await Until(facade, prompts, _ => facade.CurrentPhase == StepStateType.PostCombatMain);
        var knight = Find(facade.Alice, Knight);
        knight.IsRenowned.Should().BeTrue();
        Counters(knight).Should().Be(1);
        facade.Bob.LifeTotal.Should().Be(counterFirst ? 14 : 13);
    }

    private static bool IsFirstStrikePriority(GameFacade game, PromptDto prompt) =>
        prompt.PlayerId == game.Alice.Id && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
        && game.CurrentPhase == StepStateType.CombatDamage && game.LiveStack.Top is TriggeredAbility { KeywordName: Keyword };

    private static GameFacade ReplayPosition()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        var table = LiveTable.Create(
            new Seat(Hand: ["Tale's End"], Battlefield: [Knight, "Island", "Island"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        using var scope = table.Facade.Game.EnterScope();
        table.Facade.Game.Services.Effects.Register(AbilityEffects.Grant(Find(table.Alice, Knight), "Double strike"));
        return table.Facade;
    }

    private static Permanent Find(Player player, string name) =>
        (Permanent)player.Zones.Battlefield.CardsView.Single(card => card.Name == name);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> Until(GameFacade game, ChannelReader<PromptDto> prompts, Func<PromptDto, bool> stop)
    {
        while (true)
        {
            var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (stop(prompt)) return prompt;
            var answer = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt);
            await Submit(game, prompt, answer);
        }
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
