using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using SpellOnStack = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class VerixBladewingInAGameTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task NestedForksCarryTheKickedSpellCopyAndTheWaitingOrStackedEntry(int stage)
    {
        using var game = new TestGame(bob: new(), carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var source = game.Place(game.Alice, Verix, ZoneType.Hand);
        var spell = await Cast(game, game.Alice, source, kicked: true);
        if (stage == 0)
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Players[3]);
        else
        {
            await ResolveTop(game);
            if (stage == 2) await StackTriggers(game);
            game.Leave(source, ZoneType.Exile);
        }

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        foreach (var copy in new[] { fork, nested })
        {
            Assert.True(copy.State.IsComplete);
            using var scope = copy.Driver.Open();
            copy.Driver.SetPosition(copy.Game.Players[0], 1, StepStateType.PreCombatMain);
            if (stage == 0)
            {
                var recreated = Assert.IsType<SpellOnStack>(copy.Game.Services.Stack.Top);
                Assert.True(recreated.IsCopy);
                Assert.True(recreated.WasKicked);
                Assert.Same(copy.Game.Players[3], recreated.Controller);
            }
            await copy.Driver.PriorityRoundAsync();

            VerifyKarox(Assert.Single(KaroxFor(copy.Game.Players[0])), copy.Game.Players[0]);
            if (stage == 0) VerifyKarox(Assert.Single(KaroxFor(copy.Game.Players[3])), copy.Game.Players[3]);
            else Assert.Empty(KaroxFor(copy.Game.Players[3]));
            Assert.Equal(stage == 0 ? ZoneType.Battlefield : ZoneType.Exile, copy.State.CardMap[source.InstanceId].Zone);
        }
        Assert.Empty(game.Players.SelectMany(KaroxFor));

        static SandboxGame Fork(Majik.Core.Game.Game from) =>
            SandboxGame.From(from.Players, new GameRandom(70233), _ => new ScriptedAgent { PlainAnswers = true },
                from.Services.Stack, from.Services.TurnState, from.Services.Cards);
    }

    [Fact]
    public async Task FourSeatReplayCanResumeTheKickedSpellAndItsEntryTrigger()
    {
        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(349508014));
            var table = LiveTable.Create(new Seat(Hand: [Verix], Battlefield: Enumerable.Repeat("Mountain", 7).ToArray()),
                new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        var live = Position();
        using var facade = live.Facade;
        var source = live.In(live.Alice, ZoneType.Hand, Verix);
        var snapshots = new List<(GameSnapshot Snapshot, string State, bool HasSpell)>();
        live.Observe = offer =>
        {
            if (offer.PlayerId != live.Alice.Id || !offer.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (snapshots.Count == 0 && facade.LiveStack.Top is SpellOnStack spell && spell.Card.InstanceId == source.InstanceId)
            {
                Assert.True(spell.WasKicked);
                snapshots.Add((facade.SaveSnapshot(), Fingerprint(facade), true));
            }
            else if (snapshots.Count == 1 && facade.LiveStack.Top is TriggeredAbility firing
                && firing.Source is Card bearer && bearer.InstanceId == source.InstanceId)
            {
                Assert.Equal(bearer.Ref, firing.SourceObject);
                snapshots.Add((facade.SaveSnapshot(), Fingerprint(facade), false));
            }
        };

        var announced = false;
        await live.RunAsync(offer =>
        {
            if (announced || facade.CurrentPhase != StepStateType.PreCombatMain
                || offer.LegalActions?.CastOptions?.SingleOrDefault(option =>
                    option.CardInstanceId == source.InstanceId && option.Kind == "Kicked") is not { } kicker)
                return null;
            Assert.Equal("{5}{R}{R}", kicker.ManaCost);
            announced = true;
            return new CastSpellCommand(source.InstanceId, [], null, null, kicker.Id);
        });
        live.Problems.Should().BeEmpty();
        snapshots.Should().HaveCount(2);
        VerifyKarox(Assert.Single(KaroxFor(live.Alice)), live.Alice);

        foreach (var (snapshot, expected, hasSpell) in snapshots)
        {
            var payload = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
            using var replay = await GameFacade.FromSnapshot(payload, () => Position().Facade).WaitAsync(HangGuard.Bound);
            Assert.Equal(expected, Fingerprint(replay));
            if (hasSpell) Assert.True(Assert.IsType<SpellOnStack>(replay.LiveStack.Top).WasKicked);
            else
            {
                var trigger = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
                Assert.Equal(Assert.IsAssignableFrom<Card>(trigger.Source).Ref, trigger.SourceObject);
            }

            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            var active = replay.Seats.Single(player => replay.RemoteAgentOf(player.Id).HasPending).Id;
            while (replay.LiveStack.Count > 0)
            {
                await replay.SubmitAsync(new PassPriorityCommand { PlayerId = active }).WaitAsync(HangGuard.Bound);
                active = (await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).PlayerId;
            }
            VerifyKarox(Assert.Single(KaroxFor(replay.Alice)), replay.Alice);
        }

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
