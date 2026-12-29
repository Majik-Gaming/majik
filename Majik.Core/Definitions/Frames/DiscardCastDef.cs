using Majik.Core.Abilities;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

internal enum DiscardCastKind { Madness, Mayhem }

/// <summary>A printed alternative mana cost tied to discarding this card (CR 118.9, 702.35a, 702.187b).</summary>
internal sealed record DiscardCastDef(DiscardCastKind Kind, string Price) : FrameDef
{
    public string Price { get; } = DiscardCastFamily.IsSupportedPrice(Kind, Price)
        ? Price : throw new ArgumentException("A discard cast needs a supported printed mana price.", nameof(Price));

    internal override void Materialize(FrameBuildContext context)
    {
        context.PrintedDiscardCast(Kind, ValueObjects.ManaCost.Parse(Price));
        context.AddMarker(new KeywordAbility(Kind.ToString(), context.Card, context.Owner) { Parameter = Price });
    }
}
