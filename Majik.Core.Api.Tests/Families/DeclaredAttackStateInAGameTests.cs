using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Firings about a declaration while the table changes under them, and in a copy and a saved game.</summary>
public sealed class DeclaredAttackStateInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAttackerThatPhasedOutGetsNothing(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Angelic Guardian");
        var gone = Bear(game, game.Alice);
        var stays = Bear(game, game.Alice);
        await Declare(game, game.Alice, (gone, game.Bob), (stays, game.Players[^1]));
        using (game.Game.EnterScope()) PhaseGroups.Apply([gone], []);
        await game.ResolveAsync();
        using (game.Game.EnterScope()) PhaseGroups.Apply([], [gone]);
        // It is the same object again, but it wasn't there when the set was fixed (CR 611.2c, 702.26b).
        Assert.False(gone.HasEffectiveKeyword("Indestructible"));
        Assert.True(stays.HasEffectiveKeyword("Indestructible"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWatcherThatPhasedOutStillPaysAndNoLongerCountsItself(int seats)
    {
        using var game = Seats(seats);
        var source = (Permanent)game.Place(game.Alice, "Attuma, Atlantean Warlord");
        game.Place(game.Alice, "Angelic Exaltation");
        var fish = (Permanent)game.Place(game.Alice, "Merfolk Windrobber");
        var power = fish.GetEffectivePower();
        var hand = game.Alice.Zones.Hand.Count;
        await Declare(game, game.Alice, (fish, game.Bob));
        using (game.Game.EnterScope()) PhaseGroups.Apply([source], []);
        await game.ResolveAsync();
        Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);
        // Only the attacker is left to count, and Attuma's own bonus is gone (CR 608.2h, 702.26b).
        Assert.Equal(power - 1 + 1, fish.GetEffectivePower());
    }

    [Fact]
    public async Task ThePlayersWhoLeaveTakeOnlyTheirOwnPartWithThem()
    {
        using var game = Seats(4);
        var walker = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), game.Alice));
        game.Place(game.Alice, "Oath of Kaya");
        await game.ResolveAsync();
        var curse = (Permanent)game.Place(game.Alice, "Curse of Vitality");
        curse.AttachAura(game.Bob);
        var life = game.Alice.LifeTotal;
        await Declare(game, game.Carol, (Bear(game, game.Carol), walker), (Bear(game, game.Carol), game.Bob));
        Assert.Equal(2, game.Services.Stack.GetAll().Count);
        // The attacker leaves: the Oath still gives its life, the Curse its first reward (CR 800.4a, 608.2c).
        game.Game.Leave(game.Carol, LeaveReason.Conceded);
        await game.ResolveAsync();
        Assert.Equal(life + 4, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task TheAttackedPlayerMayLeaveBeforeTheDraw()
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Attuma, Atlantean Warlord");
        var blade = (Permanent)game.Place(game.Alice, "Reaper's Talisman");
        var fish = (Permanent)game.Place(game.Alice, "Merfolk Windrobber");
        blade.AttachTo(fish);
        var (hand, life) = (game.Alice.Zones.Hand.Count, game.Alice.LifeTotal);
        await Declare(game, game.Alice, (fish, game.Bob));
        game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();
        Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);
        Assert.Equal(life + 2, game.Alice.LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
    }

    [Fact]
    public async Task EveryWatcherOfOneDeclarationGoesOnTheStackInTurnOrder()
    {
        using var game = Seats(4);
        foreach (var seat in game.Players) game.Place(seat, seat == game.Alice ? "Attuma, Atlantean Warlord" : "Orim's Prayer");
        game.Place(game.Alice, "Agent 13, Sharon Carter");
        game.Place(game.Alice, "Ancestor Dragon");
        game.Place(game.Carol, "Everett K. Ross, Hapless Attaché");
        var fish = Enumerable.Range(0, 4).Select(_ => (Permanent)game.Place(game.Alice, "Merfolk Windrobber")).ToArray();
        var walker = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), game.Bob));
        await Declare(game, game.Alice, (fish[0], game.Carol), (fish[1], game.Carol), (fish[2], walker), (fish[3], game.Bob));
        // One draw for each player attacked, the Dragon once, nothing for the seat that isn't attacked (CR 508.3b, 603.3b).
        var seats = game.Players.ToList();
        var stack = game.Services.Stack.ObjectsTopFirst.OfType<TriggeredAbility>()
            .Select(ability => (Seat: seats.IndexOf(ability.Controller!), ((ICard)ability.Source!).Name)).ToArray();
        Assert.Equal(
            ["0 Ancestor Dragon", "0 Attuma, Atlantean Warlord", "0 Attuma, Atlantean Warlord", "1 Orim's Prayer",
                "2 Everett K. Ross, Hapless Attaché", "2 Orim's Prayer"],
            stack.Select(row => $"{row.Seat} {row.Name}").Order(StringComparer.Ordinal));
        // The active player's are at the bottom, so they resolve last.
        Assert.Equal(stack.Select(row => row.Seat).OrderDescending(), stack.Select(row => row.Seat));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheGameKeepsTheDeclaredCreatures(bool stacked)
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Angelic Guardian");
        game.Place(game.Alice, "Attuma, Atlantean Warlord");
        var fish = (Permanent)game.Place(game.Alice, "Merfolk Windrobber");
        var late = Bear(game, game.Alice);
        game.SetTurn(game.Alice, StateMachine.StepStateType.DeclareAttackers);
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (fish, game.Bob));
        if (stacked) await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);

        var first = Copy(game.Players, game.Services, game.Context());
        var second = Copy(first.State.Players, first.Game.Services, first.Driver.ContextFor(first.State.Players[0]));
        Assert.Equal(await Resolved(first), await Resolved(second));

        async Task<(bool, bool, int)> Resolved(SandboxGame copy)
        {
            var alice = copy.State.Players[0];
            var hand = alice.Zones.Hand.Count;
            using (copy.Driver.Open()) await copy.Driver.PriorityRoundAsync();
            Assert.Equal(hand + 1, alice.Zones.Hand.Count);
            var seen = (Has(fish), Has(late), alice.Zones.Hand.Count);
            Assert.True(seen.Item1);
            Assert.False(seen.Item2);
            return seen;

            bool Has(Permanent card) => ((Permanent)copy.State.CardMap[card.InstanceId]).HasEffectiveKeyword("Indestructible");
        }

        static SandboxGame Copy(IReadOnlyList<Players.Player> players, GameServices services, GameContext context) =>
            SandboxGame.From(players, new GameRandom(7565), _ => new ScriptedAgent { PlainAnswers = true },
                services.Stack, context.TurnState, services.Cards);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASavedGameReplaysTheFiringsOfTheDeclaration(bool alone)
    {
        const int seed = 7565;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (live.LiveStack.Count == 0) prompt = await Answer(live, prompts, prompt, Command(live, prompt));
        Assert.Equal(alone ? 3 : 2, live.LiveStack.Count);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var atSave = Fingerprint(live);
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            game => game.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(atSave, Fingerprint(replay));
        Assert.Equal(await Finish(live, prompts, prompt), await Finish(replay, replayPrompts, restored));

        async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto current)
        {
            while (game.LiveStack.Count > 0) current = await Answer(game, queue, current, new PassPriorityCommand());
            var fish = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().First(card => card.Name == "Merfolk Windrobber");
            Assert.True(fish.HasEffectiveKeyword("Indestructible"));
            Assert.Equal(alone, fish.GetEffectivePower() > 2);
            return Fingerprint(game);
        }

        GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: ["Angelic Guardian", "Attuma, Atlantean Warlord", "Angelic Exaltation", "Merfolk Windrobber", "Grizzly Bears"],
                Library: ["Forest", "Forest", "Forest"]),
            new Seat(Library: ["Forest", "Forest", "Forest"])).Facade;

        GameCommand Command(GameFacade game, PromptDto current) => current.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
            ? new DeclareAttackersCommand([.. game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(card => card.Name == "Merfolk Windrobber" || !alone && card.Name == "Grizzly Bears")
                .Select(card => new AttackerDeclarationDto(card.InstanceId, game.Bob.Id))])
            : SnapshotReplayTests.NextCommand(game, current);

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto current, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }
    }
}
