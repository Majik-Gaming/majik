using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using SpellOnStack = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PermanentGiftInAGameTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheSpellAndTheExactEntryFiringsRebuildInNestedForks(int stage)
    {
        using var live = new TestGame(bob: Draws, carol: Draws, dave: Draws);
        var recipient = live.Players[3];
        var card = live.Place(live.Alice, Scrapshooter, ZoneType.Hand);
        var artifact = live.Place(live.Carol, "Sol Ring");
        await Cast(live, live.Alice, card, recipient);
        if (stage > 0)
        {
            await EnterFromStack(live);
            if (stage == 2)
            {
                live.Script(live.Alice).QueueTargets([artifact]);
                await StackTriggers(live);
            }
            live.Leave(card, ZoneType.Exile);
        }

        var first = Fork(live.Players, live.Services);
        var nested = Fork(first.Sandbox.Game.Players, first.Sandbox.Game.Services);
        foreach (var (copy, agents) in new[] { first, nested })
        {
            using var scope = copy.Driver.Open();
            copy.Driver.SetPosition(copy.Game.Players[0], 1, StepStateType.PreCombatMain);
            if (stage < 2)
                agents[copy.Game.Players[0]].QueueTargets([copy.State.CardMap[artifact.InstanceId]]);
            if (stage == 0)
            {
                var copiedSpell = copy.Game.Services.Stack.Top.Should().BeOfType<SpellOnStack>().Subject;
                copiedSpell.GiftRecipient.Should().BeSameAs(copy.Game.Players[3]);
            }
            await copy.Driver.PriorityRoundAsync();
            copy.Game.Players[3].Zones.Hand.Count.Should().Be(1);
            copy.Game.Players.Take(3).Should().OnlyContain(player => player.Zones.Hand.Count == 0);
            copy.State.CardMap[artifact.InstanceId].Zone.Should().Be(ZoneType.Graveyard);
            copy.State.CardMap[card.InstanceId].Zone.Should().Be(stage == 0 ? ZoneType.Battlefield : ZoneType.Exile);
        }
        recipient.Zones.Hand.Count.Should().Be(0);
        artifact.Zone.Should().Be(ZoneType.Battlefield);

        static (SandboxGame Sandbox, Dictionary<Player, ScriptedAgent> Agents) Fork(
            IReadOnlyList<Player> players, GameServices services)
        {
            var agents = new Dictionary<Player, ScriptedAgent>();
            var sandbox = SandboxGame.From(players, new GameRandom(4),
                player => agents[player] = new ScriptedAgent { PlainAnswers = true }, services.Stack, services.TurnState, services.Cards);
            return (sandbox, agents);
        }
    }

    [Fact]
    public async Task SavedPriorityRebuildsTheFourthSeatPromiseAndTheTwoEntryTriggers()
    {
        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(702174));
            return LiveTable.Create(new Seat(Hand: [Scrapshooter], Battlefield: ["Forest", "Forest", "Forest"]),
                new Seat(), new Seat(Battlefield: ["Sol Ring"]), new Seat());
        }

        var live = Position();
        using var facade = live.Facade;
        var source = live.In(live.Alice, ZoneType.Hand, Scrapshooter);
        var target = live.In(live.Carol, ZoneType.Battlefield, "Sol Ring");
        var recipient = facade.Seats[3];
        live.KeepOpeningHands = true;
        live.PreferTargets.Add(target.InstanceId);
        live.PreferTargets.Add(recipient.Id);
        var saves = new List<(GameSnapshot Save, string Expected, bool Spell)>();
        var sent = false;
        live.Observe = prompt =>
        {
            if (prompt.PlayerId != live.Alice.Id || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (saves.Count == 0 && facade.LiveStack.Top is SpellOnStack spell && spell.Card.InstanceId == source.InstanceId)
            {
                spell.GiftRecipient.Should().BeSameAs(recipient);
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade), true));
            }
            else if (saves.Count == 1 && source.Zone == ZoneType.Battlefield && facade.LiveStack.Count == 2)
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade), false));
        };
        await live.RunAsync(_ =>
        {
            if (sent || facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            sent = true;
            return LiveTable.Cast(source);
        });
        live.Problems.Should().BeEmpty();
        saves.Should().HaveCount(2);
        target.Zone.Should().Be(ZoneType.Graveyard);

        foreach (var (save, expected, spell) in saves)
        {
            var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
            using var replay = await GameFacade.FromSnapshot(roundTrip, () => Position().Facade).WaitAsync(HangGuard.Bound);
            Fingerprint(replay).Should().Be(expected);
            if (spell)
            {
                replay.LiveStack.Top.Should().BeOfType<SpellOnStack>().Subject.GiftRecipient.Should().BeSameAs(replay.Seats[3]);
                continue;
            }

            replay.LiveStack.Count.Should().Be(2);
            var initialCards = replay.Seats[3].Zones.Hand.Count;
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            var active = replay.Seats.Single(player => replay.RemoteAgentOf(player.Id).HasPending).Id;
            while (replay.LiveStack.Count > 0)
            {
                await replay.SubmitAsync(new PassPriorityCommand { PlayerId = active }).WaitAsync(HangGuard.Bound);
                active = (await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).PlayerId;
            }
            replay.Seats[3].Zones.Hand.Count.Should().Be(initialCards + 1);
            replay.Seats[2].Zones.Graveyard.GetCards().Should().ContainSingle(card => card.InstanceId == target.InstanceId);
        }

        static string Fingerprint(GameFacade table) => StateFingerprint.Of(table.Seats, table.LiveStack, table.Triggers.PendingCount);
    }
}
