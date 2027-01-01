using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ResolvingBaseSizeInAGameTests
{
    [Fact]
    public async Task PendingAndResolvedFormsStayOnTheirOwnSideOfAFork()
    {
        using var live = Table.New(deck: [], atLeast: 4);
        live.SetTurn(live.Alice);
        var creature = (Permanent)live.Place(live.Bob, "Ancient Brontodon");
        var spell = live.Place(live.Alice, "Diminish", ZoneType.Hand);
        live.AddMana(live.Alice, "U");
        Assert.True(await live.CastAsync(live.Alice, spell, creature));

        var pending = SandboxGame.From(live.Players, new GameRandom(17), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, live.Services.Cards);
        Assert.True(pending.State.IsComplete);
        var copied = (Permanent)pending.State.CardMap[creature.InstanceId];
        using (pending.Driver.Open()) await pending.Driver.PriorityRoundAsync();

        Assert.Equal((1, 1), (copied.GetEffectivePower(), copied.GetEffectiveToughness()));
        Assert.Equal((9, 9), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
        Assert.Equal(1, live.Services.Stack.Count);

        var resolved = SandboxGame.From(pending.Game.Players, new GameRandom(17), _ => new ScriptedAgent { PlainAnswers = true },
            pending.Game.Services.Stack, pending.Game.Services.TurnState, pending.Game.Services.Cards);
        Assert.True(resolved.State.IsComplete);
        var copiedAgain = (Permanent)resolved.State.CardMap[copied.InstanceId];
        Assert.Equal((1, 1), (copiedAgain.GetEffectivePower(), copiedAgain.GetEffectiveToughness()));
    }

    [Fact]
    public async Task ATargetedFormWorksFromPendingAndResolvedSaves()
    {
        const int seed = 1731;
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Diminish"], Battlefield: ["Island"]),
            new Seat(Battlefield: ["Ancient Brontodon"]));

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var live = Position();
        using var facade = live.Facade;
        var card = live.In(live.Alice, ZoneType.Hand, "Diminish");
        var creature = (Permanent)live.In(live.Bob, ZoneType.Battlefield, "Ancient Brontodon");
        live.KeepOpeningHands = true;
        live.PreferTargets.Add(creature.InstanceId);
        var saves = new List<(GameSnapshot Snapshot, string State)>();
        live.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (saves.Count == 0 && facade.LiveStack.Top is Majik.Core.Spells.Spell entry && entry.Card == card
                || saves.Count == 1 && creature.GetEffectiveToughness() == 1)
                saves.Add((facade.SaveSnapshot(), State(facade)));
        };
        await live.RunAsync(live.InMain(() => LiveTable.Cast(card)));
        Assert.Empty(live.Problems);
        Assert.Equal(2, saves.Count);

        for (var i = 0; i < saves.Count; i++)
        {
            var (snapshot, state) = saves[i];
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
            Assert.Equal(state, State(replay));
            if (i != 0) continue;

            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            var player = replay.Seats.Single(seat => replay.RemoteAgentOf(seat.Id).HasPending).Id;
            while (replay.LiveStack.Count > 0)
            {
                await replay.SubmitAsync(new PassPriorityCommand { PlayerId = player }).WaitAsync(HangGuard.Bound);
                player = (await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).PlayerId;
            }
            Assert.Equal(saves[1].State, State(replay));
        }

        static string State(GameFacade game)
        {
            var creature = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().Single(p => p.Name == "Ancient Brontodon");
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true)
                + $" {creature.GetEffectivePower()}/{creature.GetEffectiveToughness()}";
        }
    }
}
