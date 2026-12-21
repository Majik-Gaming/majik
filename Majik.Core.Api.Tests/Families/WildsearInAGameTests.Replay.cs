using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Abilities;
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
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WildsearInAGameTests
{
    // The cascade a cast spell triggered is a trigger of the game: a snapshot taken while it waits on the stack is
    // rebuilt from its program, with the mana value the spell had as it was cast.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayReconstructsTheLiveGrantAndItsCascadeOnTheStack(int seats)
    {
        LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(34892));
            var caster = new Seat(Hand: [Courser], Battlefield: [Wildsear, "Plains", "Plains", "Plains"],
                Library: ["Forest", Bear, "Plains", "Swamp"]);
            return seats == 2 ? LiveTable.Create(caster, new Seat()) : LiveTable.Create(caster, new Seat(), new Seat(), new Seat());
        }

        var live = Position();
        using var facade = live.Facade;
        var courser = live.In(live.Alice, ZoneType.Hand, Courser);
        live.KeepOpeningHands = true;
        var saves = new List<(GameSnapshot Snapshot, string State)>();
        var sent = false;
        live.Observe = prompt =>
        {
            if (prompt.PlayerId != live.Alice.Id || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (saves.Count == 0 && live.IsMain && live.AliceTurn && facade.LiveStack.Count == 0)
            {
                prompt.LegalActions!.CastableCardIds.Should().Contain(courser.InstanceId);
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade)));
            }
            else if (saves.Count == 1 && facade.LiveStack.Top is TriggeredAbility { KeywordName: "Cascade" } trigger)
            {
                trigger.Source.Should().BeSameAs(courser);
                trigger.Controller.Should().BeSameAs(live.Alice);
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade)));
            }
        };
        await live.RunAsync(_ =>
        {
            if (sent || saves.Count != 1) return null;
            sent = true;
            return LiveTable.Cast(courser);
        });
        live.Problems.Should().BeEmpty();
        saves.Should().HaveCount(2);
        live.Alice.Zones.Battlefield.GetCards().Select(card => card.Name).Should().Contain([Courser, Bear],
            "the cascade resolved in the live game and cast the hit");

        var (before, state) = saves[0];
        var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(before))!;
        using var replay = await GameFacade.FromSnapshot(roundTrip, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Fingerprint(replay).Should().Be(state);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var player = replay.Seats.Single(seat => replay.RemoteAgentOf(seat.Id).HasPending);
        await replay.SubmitAsync(LiveTable.Cast(courser) with { PlayerId = player.Id }).WaitAsync(HangGuard.Bound);
        while (true)
        {
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (!next.ExpectedKinds.Contains(nameof(ChooseManaCommand))) break;
            await replay.SubmitAsync(new ChooseManaCommand([]) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        replay.LiveStack.Top.Should().BeAssignableTo<TriggeredAbility>().Which.KeywordName.Should().Be("Cascade");
        Fingerprint(replay).Should().Be(saves[1].State);

        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
    }
}
