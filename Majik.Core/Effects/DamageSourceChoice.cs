using Majik.Core.Cards;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// CR 609.7a - "a source of your choice": one object, not its card. The card is a new object once it has changed
/// zones (CR 400.7), with one exception: a chosen permanent spell is still the chosen source as the permanent it
/// becomes.
/// </summary>
/// <param name="Card">The chosen object's card.</param>
/// <param name="Incarnation">Which object of that card was chosen.</param>
/// <param name="AsSpell">The object was a spell when it was chosen.</param>
internal sealed record DamageSourceChoice(Card Card, int Incarnation, bool AsSpell)
{
    /// <summary>The object the source of <paramref name="entry"/> was, else the card as it is now.</summary>
    internal static DamageSourceChoice Of(Card card, object? entry)
    {
        var named = card.Zone is ZoneType.Battlefield or ZoneType.Stack ? null : DamageSourceScope.ObjectOf(entry);
        return new(card, named is { } source && source.CardId == card.Ref.CardId ? source.Incarnation : card.Ref.Incarnation,
            card.Zone == ZoneType.Stack);
    }

    internal bool IsSourceOf(DamageIntent intent)
    {
        if (!ReferenceEquals(intent.Source, Card)) return false;
        var dealing = intent.SourceInfo?.Object ?? Card.Ref;
        if (dealing.Incarnation == Incarnation) return true;
        // From the stack straight to the battlefield: the spell resolved and became this permanent.
        return AsSpell && dealing.Incarnation == Incarnation + 1
            && (intent.SourceInfo?.LastKnown?.Zone ?? Card.Zone) == ZoneType.Battlefield;
    }
}
