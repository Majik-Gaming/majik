using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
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

/// <summary>The restriction in copies of a game, in a saved game and on random boards (CR 509.1b, 514.2, 514.3a).</summary>
public sealed class CombatRestrictionCopiesInAGameTests
{
    private static ActivatedAbility Ability(Permanent source) =>
        source.Abilities.OfType<ActivatedAbility>().Single(a => a.Label!.Contains(" this turn", StringComparison.Ordinal));

    private static async Task Activate(TestGame game, Permanent source, string mana, Permanent target)
    {
        source.ClearSummoningSickness();
        game.AddMana(source.Controller!, mana);
        (await game.ActivateAsync(source.Controller!, Ability(source), [target])).Should().BeTrue($"{source.Name} is activated");
    }

    // Plan test 12: a trigger in cleanup makes another cleanup step (CR 514.3a).
    [Fact]
    public async Task ARepeatedCleanupEndsTheRestrictionOnce()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var mage = (Permanent)game.Place(game.Alice, "Crafty Pathmage");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var mako = (Permanent)game.Place(game.Alice, "Marauding Mako");
        foreach (var _ in Enumerable.Range(0, 8)) game.Place(game.Alice, "Forest", ZoneType.Hand);
        await Activate(game, mage, "", bears);
        await game.ResolveAsync();
        var power = ((Creature)mako).Power;

        await game.RunTurnAsync(game.Alice);

        ((Creature)mako).Power.Should().BeGreaterThan(power, "the discard in cleanup triggered it, so cleanup ran again");
        game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotBeBlocked).Should().BeFalse("CR 514.2");
    }

    // Plan test 37.
    [Fact]
    public async Task ACopyOfTheGameAndACopyOfThatKeepTheRestrictionUntilTheirOwnCleanup()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var mage = (Permanent)game.Place(game.Alice, "Crafty Pathmage");
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await Activate(game, mage, "", bears);
        await game.ResolveAsync();
        static ScriptedAgent Agent(Player _) => new() { PlainAnswers = true };

        var copy = SandboxGame.From(game.Players, new GameRandom(1), Agent,
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using var open = copy.Driver.Open();
        var nested = SandboxGame.From(copy.Game.Players, new GameRandom(1), Agent,
            copy.Game.Services.Stack, copy.Game.Services.TurnState, copy.Game.Services.Cards);
        using var openNested = nested.Driver.Open();
        var copied = (Permanent)copy.State.CardMap[bears.InstanceId];
        var player = nested.State.PlayerFor(copy.State.PlayerFor(game.Alice));
        var copiedTwice = (Permanent)nested.State.CardMap[bears.InstanceId];
        copy.Game.Services.Effects.HasRestriction(copied, CombatRestriction.CannotBeBlocked).Should().BeTrue();
        nested.Game.Services.Effects.HasRestriction(copiedTwice, CombatRestriction.CannotBeBlocked).Should().BeTrue();

        await nested.Driver.RunTurnAsync(player, 1);

        nested.Game.Services.Effects.HasRestriction(copiedTwice, CombatRestriction.CannotBeBlocked).Should().BeFalse("CR 514.2");
        copy.Game.Services.Effects.HasRestriction(copied, CombatRestriction.CannotBeBlocked).Should().BeTrue("its own cleanup has not come");
        game.Services.Effects.HasRestriction(bears, CombatRestriction.CannotBeBlocked).Should().BeTrue("the live game is untouched");
    }

    // Plan test 38: saved with the ability on the stack, restored and played on.
    [Fact]
    public async Task ASavedGameWithTheAbilityOnTheStackPlaysOnTheSame()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Battlefield: ["Hall Monitor", "Mountain", "Mountain"]), new Seat(Battlefield: ["Grizzly Bears"]));
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6234));
        var table = Position();
        table.KeepOpeningHands = true;
        using var facade = table.Facade;
        var monitor = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hall Monitor");
        var bears = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        monitor.ClearSummoningSickness();
        table.PreferTargets.Add(bears.InstanceId);
        var activation = Ability(monitor);
        GameSnapshot? saved = null;
        string? onStack = null;
        string? resolved = null;
        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        table.Observe = prompt =>
        {
            if (saved is null && prompt.PlayerId == table.Alice.Id && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && table.StackCount == 1)
            {
                saved = facade.SaveSnapshot();
                onStack = Fingerprint(facade);
            }
            else if (saved is not null && resolved is null && table.StackCount == 0 &&
                prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                resolved = Fingerprint(facade);
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(monitor.InstanceId, activation.Id)), maxTurns: 1);
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();
        resolved.Should().NotBeNull();

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(6234));
        using var restored = await GameFacade.FromSnapshot(snapshot, () =>
        {
            var again = Position();
            ((Permanent)again.In(again.Alice, ZoneType.Battlefield, "Hall Monitor")).ClearSummoningSickness();
            return again.Facade;
        }).WaitAsync(HangGuard.Bound);
        var rebuilt = restored.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Grizzly Bears");
        restored.LiveStack.GetAll().Should().ContainSingle();
        Fingerprint(restored).Should().Be(onStack);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = restored.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var seat = restored.Seats.Single(player => restored.RemoteAgentOf(player.Id).HasPending).Id;
        while (restored.LiveStack.GetAll().Count > 0)
        {
            await restored.SubmitAsync(new PassPriorityCommand { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            seat = (await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).PlayerId;
        }

        restored.Game.Services.Effects.HasRestriction(rebuilt, CombatRestriction.CannotBlock).Should().BeTrue();
        Fingerprint(restored).Should().Be(resolved);
    }

    // The offer a client is sent (#4156): the same creature is left out of EligibleBlockerIds.
    [Fact]
    public async Task TheBlockPromptLeavesTheRestrictedCreatureOut()
    {
        var table = LiveTable.Create(
            new Seat(Battlefield: ["Hall Monitor", "Grizzly Bears", "Mountain", "Mountain"]),
            new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"]));
        using var facade = table.Facade;
        var monitor = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hall Monitor");
        var attacker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var bears = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var giant = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        monitor.ClearSummoningSickness();
        attacker.ClearSummoningSickness();
        table.PreferTargets.Add(bears.InstanceId);
        table.Attack.Add(attacker.InstanceId);
        var activation = Ability(monitor);

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(monitor.InstanceId, activation.Id)), maxTurns: 1);

        table.Problems.Should().BeEmpty();
        var blocks = table.Prompts.Single(p => p.PlayerId == table.Bob.Id && p.EligibleBlockerIds is not null);
        blocks.EligibleBlockerIds.Should().Contain(giant.InstanceId).And.NotContain(bears.InstanceId);
    }

    // Plan test 40: the judge of blocks says what the printed words say, on boards with 0 to 4 of these effects.
    [Fact]
    public async Task RandomBoardsAreJudgedAsThePrintedWordsSay()
    {
        var random = new System.Random(6234);
        for (var board = 0; board < 40; board++)
        {
            using var game = new TestGame();
            var attackers = Enumerable.Range(0, 4).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
            var blockers = Enumerable.Range(0, 4).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
            var unblockable = new HashSet<Permanent>();
            var cannotBlock = new HashSet<Permanent>();
            var effects = random.Next(5);
            for (var i = 0; i < effects; i++)
            {
                var all = attackers.Concat(blockers).ToArray();
                var target = all[random.Next(all.Length)];
                var (name, mana) = random.Next(3) switch
                {
                    0 => ("Crafty Pathmage", ""),
                    1 => ("Hall Monitor", "RC"),
                    _ => ("Thundersong Trumpeter", ""),
                };
                var source = (Permanent)game.Place(game.Alice, name);
                await Activate(game, source, mana, target);
                await game.ResolveAsync();
                if (name == "Crafty Pathmage") unblockable.Add(target);
                else cannotBlock.Add(target);
            }

            foreach (var attacker in attackers)
                foreach (var blocker in blockers)
                    BlockLegality.CanBlock(blocker, attacker, out _, game.Services.Effects).Should().Be(
                        !unblockable.Contains(attacker) && !cannotBlock.Contains(blocker), $"board {board}");
        }
    }
}
