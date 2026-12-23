using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A save taken while an Aura's granted trigger is on the stack rebuilds the same game (CR 113.7a).</summary>
[Trait("Category", "Guard")]
public sealed class AttachedGrantedTriggerReplayTests
{
    private const int Seed = 7411;

    [Fact]
    public async Task ASaveWithTheGrantedTriggerOnTheStackRebuildsIt()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var original = table.Facade;
        var host = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        var aura = (Permanent)table.In(table.Alice, ZoneType.Hand, "Take Flight");
        table.PreferTargets.Add(host.InstanceId);
        table.Attack.Add(host.InstanceId);
        GameSnapshot? saved = null;
        string? fingerprint = null;
        var fired = 0;
        original.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(_ => fired++);
        var cast = table.InMain(() => LiveTable.Cast(aura));

        await table.RunAsync(prompt =>
        {
            if (saved is null && fired > 0 && table.StackCount > 0)
            {
                saved = original.SaveSnapshot();
                fingerprint = Fingerprint(original);
            }
            return cast(prompt);
        }, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(1, fired);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(Assert.IsType<GameSnapshot>(saved), () => Position().Facade)
            .WaitAsync(HangGuard.Bound);
        Assert.Equal(fingerprint, Fingerprint(replay));
        Assert.Equal(1, replay.LiveStack.Count);
    }

    private static LiveTable Position()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Take Flight"], Battlefield: ["Island", "Island", "Island", "Island", "Memnite"]),
            new Seat());
        table.KeepOpeningHands = true;
        return table;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
