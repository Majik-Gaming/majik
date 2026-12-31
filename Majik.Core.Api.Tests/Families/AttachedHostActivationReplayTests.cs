using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A game saved while an Aura's ability waits on the stack, its Aura already gone as the price, goes on the same way.</summary>
[OwnCardRows("a game restored while the ability waits goes on the same way")]
public sealed class AttachedHostActivationReplayTests
{
    [Theory]
    [InlineData("Cooped Up"), InlineData("Crown of Vigor"), InlineData("Carapace"), InlineData("Phantom Wings")]
    public async Task ARestoredActivationStillKnowsItsCreature(string name)
    {
        const int seed = 7558;
        LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: [name, "Grizzly Bears", "Plains", "Plains", "Plains"]),
                new Seat(Battlefield: ["Grizzly Bears"]));
            table.KeepOpeningHands = true;
            ((Permanent)table.In(table.Alice, ZoneType.Battlefield, name))
                .AttachTo((Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears"));
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var aura = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
        var ability = Assert.Single(aura.Abilities.OfType<ActivatedAbility>());
        GameSnapshot? saved = null;
        string? waiting = null;
        table.Observe = prompt =>
        {
            if (saved is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || table.StackCount != 1) return;
            saved = live.SaveSnapshot();
            waiting = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(aura.InstanceId, ability.Id)));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        Assert.Equal(waiting, StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount));
        var host = restored.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().Single(card => card.Name == "Grizzly Bears");

        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        while (restored.LiveStack.GetAll().Any())
        {
            await restored.SubmitAsync(new PassPriorityCommand { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }

        Assert.Equal(name switch { "Cooped Up" => ZoneType.Exile, "Phantom Wings" => ZoneType.Hand, _ => ZoneType.Battlefield }, host.Zone);
        if (name == "Carapace") Assert.Equal(1, host.RegenerationShieldCount);
        if (name == "Crown of Vigor")
            Assert.All(restored.Seats.SelectMany(seat => seat.Zones.Battlefield.GetCards()).Where(card => card.Name == "Grizzly Bears"),
                bear => Assert.Equal(3, ((Permanent)bear).GetEffectivePower()));
    }
}
