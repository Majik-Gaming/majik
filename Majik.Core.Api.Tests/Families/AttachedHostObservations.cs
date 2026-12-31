using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Observes the attached permanent named by the printed instruction independently of the engine reader.</summary>
internal enum AttachedHostObservation
{
    Regenerate, Tap, Untap, Exile, Return, ReturnBoth, Shuffle, Third,
}

internal static class AttachedHostObservations
{
    internal static (AttachedHostObservation Action, bool Equipment)? Read(string words)
    {
        var equipment = words.Contains("equipped creature", StringComparison.Ordinal);
        var subject = equipment ? "equipped creature"
            : words.Contains("enchanted permanent", StringComparison.Ordinal) ? "enchanted permanent" : "enchanted creature";
        var normalized = words.Replace(subject, "host", StringComparison.Ordinal);
        AttachedHostObservation? action = normalized switch
        {
            "Regenerate host" => AttachedHostObservation.Regenerate,
            "Tap host" => AttachedHostObservation.Tap,
            "Untap host" => AttachedHostObservation.Untap,
            "Exile host" => AttachedHostObservation.Exile,
            "Return host to its owner's hand" => AttachedHostObservation.Return,
            "Return host and this Aura to their owners' hands" => AttachedHostObservation.ReturnBoth,
            "Shuffle host into its owner's library" => AttachedHostObservation.Shuffle,
            "Put host into its owner's library third from the top" => AttachedHostObservation.Third,
            _ => null,
        };
        return action is { } known && normalized != words ? (known, equipment) : null;
    }

    internal static int AddsToHand(AttachedHostObservation action, Player seat, Permanent host, Permanent source) =>
        (action is AttachedHostObservation.Return or AttachedHostObservation.ReturnBoth && !host.IsToken && host.Owner == seat ? 1 : 0)
            + (action == AttachedHostObservation.ReturnBoth && !source.IsToken && source.Owner == seat ? 1 : 0);

    internal static Action<int> Watch(AttachedHostObservation action, TestGame game, Permanent source, Permanent host)
    {
        var moves = game.Record<CardMovedEvent>();
        var library = action switch
        {
            AttachedHostObservation.Shuffle => LibraryMoveObserver.Read("Shuffle enchanted creature into its owner's library"),
            AttachedHostObservation.Third => LibraryMoveObserver.Read("Put enchanted creature into its owner's library third from the top"),
            _ => null,
        };
        var placed = library?.Watch(game, [host]);
        var shields = host.RegenerationShieldCount;
        var decoys = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>()
            .Where(permanent => permanent != host && permanent != source)
            .Select(permanent => (Permanent: permanent, permanent.Zone, permanent.IsTapped, permanent.RegenerationShieldCount)).ToArray();

        return times =>
        {
            switch (action)
            {
                case AttachedHostObservation.Regenerate:
                    Assert.Equal(shields + times, host.RegenerationShieldCount);
                    break;
                case AttachedHostObservation.Tap:
                    Assert.True(host.IsTapped);
                    break;
                case AttachedHostObservation.Untap:
                    Assert.False(host.IsTapped);
                    break;
                case AttachedHostObservation.Exile:
                    Assert.Equal(ZoneType.Exile, host.Zone);
                    break;
                case AttachedHostObservation.Return:
                case AttachedHostObservation.ReturnBoth:
                    Assert.Contains(host, host.Owner!.Zones.Hand.CardsView);
                    if (action == AttachedHostObservation.ReturnBoth && !source.IsToken
                        && !moves.Any(move => move.Card == source && move.ToZone != ZoneType.Hand))
                        Assert.Contains(source, source.Owner!.Zones.Hand.CardsView);
                    break;
                case AttachedHostObservation.Shuffle:
                case AttachedHostObservation.Third:
                    placed!(times);
                    break;
            }

            foreach (var other in decoys)
            {
                Assert.Equal(other.Zone, other.Permanent.Zone);
                Assert.Equal(other.IsTapped, other.Permanent.IsTapped);
                Assert.Equal(other.RegenerationShieldCount, other.Permanent.RegenerationShieldCount);
            }
        };
    }
}
