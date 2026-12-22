using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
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
using StackSpell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ArachnogenesisInAGameTests
{
    [Fact]
    public async Task PendingAndResolvedForksUseTheirOwnCombatAndTheirOwnProtection()
    {
        using var live = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var direct = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        var other = (Permanent)live.Place(live.Bob, "Hill Giant");
        live.SetTurn(live.Bob, StepStateType.DeclareAttackers, turn: 2);
        LiveAttack.Declare(live.Bob, live.Alice, direct);
        LiveAttack.Declare(live.Bob, live.Carol, other);
        var card = live.Place(live.Alice, Arachnogenesis, ZoneType.Hand);
        await PayAndCast(live, live.Alice, card);
        var first = Copy(live.Players, live.Services);
        var sibling = Copy(live.Players, live.Services);
        var firstAlice = first.State.PlayerFor(live.Alice);
        var siblingAlice = sibling.State.PlayerFor(live.Alice);
        first.State.IsComplete.Should().BeTrue();
        sibling.State.IsComplete.Should().BeTrue();

        using (first.Driver.Open()) await first.Driver.PriorityRoundAsync();
        CheckSpiders(firstAlice, 1);
        ShieldCount(first.Game.Services).Should().Be(1);
        ShieldCount(live.Services).Should().Be(0);
        ShieldCount(sibling.Game.Services).Should().Be(0);
        live.Services.Stack.Count.Should().Be(1);
        CheckSpiders(live.Alice, 0);

        using (sibling.Driver.Open())
        {
            var changed = sibling.State.CardMap[direct.InstanceId];
            sibling.Game.Services.Zones.MoveCard(changed, ZoneType.Battlefield, ZoneType.Exile);
            await sibling.Driver.PriorityRoundAsync();
        }
        CheckSpiders(siblingAlice, 0);
        ShieldCount(sibling.Game.Services).Should().Be(1);

        var nested = Copy(first.Game.Players, first.Game.Services);
        var nestedAlice = nested.State.PlayerFor(firstAlice);
        ShieldCount(nested.Game.Services).Should().Be(1);
        await nested.ResumeAsync(PhaseStateType.Combat, nested.State.PlayerFor(first.State.PlayerFor(live.Bob)),
            turnNumber: 2, maxTurns: 2, within: StepStateType.DeclareBlockers, declaring: true);
        nested.Game.Players.Should().OnlyContain(player => player.LifeTotal == 20);
        CheckSpiders(nestedAlice, 1);
        ShieldCount(nested.Game.Services).Should().Be(0);
        ShieldCount(first.Game.Services).Should().Be(1);
        ShieldCount(live.Services).Should().Be(0);

        await live.ResolveAsync();
        CheckSpiders(live.Alice, 1);
        ShieldCount(live.Services).Should().Be(1);

        static SandboxGame Copy(IReadOnlyList<Player> players, GameServices services) =>
            SandboxGame.From(players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
                services.Stack, services.TurnState, services.Cards);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveAndReplayKeepTheCurrentCombatTheTokenCountAndTheShield(int seats)
    {
        const int seed = 34893;
        LiveTable Position()
        {
            var caster = new Seat(Hand: [Arachnogenesis], Battlefield: ["Forest", "Forest", "Forest"]);
            var foe = new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"]);
            var table = seats == 2 ? LiveTable.Create(caster, foe) : LiveTable.Create(caster, foe, new Seat(), new Seat());
            foreach (var creature in table.Bob.Zones.Battlefield.CardsView)
                table.BobAttacks.Add((creature.InstanceId, () => table.Alice.Id));
            return table;
        }

        using var liveIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var live = Position();
        using var facade = live.Facade;
        var spell = live.In(live.Alice, ZoneType.Hand, Arachnogenesis);
        live.KeepOpeningHands = true;
        var saved = new List<(GameSnapshot Snapshot, string State)>();
        var sent = false;
        live.Observe = prompt =>
        {
            if (prompt.PlayerId != live.Alice.Id || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (saved.Count == 0 && facade.LiveStack.Top is StackSpell stacked && stacked.Card.InstanceId == spell.InstanceId)
            {
                facade.Game.Combat!.Attacks.Should().HaveCount(2);
                ShieldCount(facade.Game.Services).Should().Be(0);
                saved.Add((facade.SaveSnapshot(), Fingerprint(facade)));
            }
            else if (saved.Count == 1 && ShieldCount(facade.Game.Services) == 1)
            {
                CheckSpiders(live.Alice, 2);
                saved.Add((facade.SaveSnapshot(), Fingerprint(facade)));
            }
        };
        await live.RunAsync(prompt =>
        {
            if (sent || facade.CurrentPhase != StepStateType.DeclareAttackers) return null;
            prompt.LegalActions!.CastableCardIds.Should().Contain(spell.InstanceId);
            sent = true;
            return LiveTable.Cast(spell);
        }, firstPlayerSlot: 1);
        live.Problems.Should().BeEmpty();
        live.Prompts.Should().NotContain(prompt => prompt.ExpectedKinds.Contains(nameof(ChooseXCommand)));
        saved.Should().HaveCount(2);
        live.Alice.LifeTotal.Should().Be(20);
        ShieldCount(facade.Game.Services).Should().Be(0);

        for (var i = 0; i < saved.Count; i++)
        {
            var (snapshot, state) = saved[i];
            var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(roundTrip, () => Position().Facade).WaitAsync(HangGuard.Bound);
            Fingerprint(replay).Should().Be(state);
            if (i == 1) continue;

            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            var seat = replay.Seats.Single(player => replay.RemoteAgentOf(player.Id).HasPending).Id;
            while (replay.LiveStack.Count > 0)
            {
                await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat }).WaitAsync(HangGuard.Bound);
                seat = (await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).PlayerId;
            }
            Fingerprint(replay).Should().Be(saved[1].State);
        }

        static string Fingerprint(GameFacade facade) =>
            $"{StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true)}|" +
            $"{ShieldCount(facade.Game.Services)}|{facade.Game.Combat?.Attacks.Count}";
    }

    private static int ShieldCount(GameServices services) =>
        services.Replacements.Registered<DamageIntent>().OfType<PreventAllCombatDamageShield>().Count();
}
