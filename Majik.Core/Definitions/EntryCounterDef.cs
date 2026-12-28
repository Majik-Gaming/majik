using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>Additional counters for a proposed entry that meets the given conditions (CR 614.1c, 614.12).</summary>
public sealed record EntryCounterDef(CounterType Counter, QuantityDef Amount, CardType? Type = null,
    CardSubtype? Subtype = null, bool ManaCostContainsX = false)
{
    internal bool Matches(ZoneMoveIntent entry) =>
        (Type is null || entry.EntersWithType(Type.Value))
        && (Subtype is null || entry.EntersWithSubtype(Subtype.Value))
        && (!ManaCostContainsX || ManaCost.Parse(entry.ManaCostOnEntry ?? "").HasX);

    internal string? SourceIn(DefinitionSourceWriter writer)
    {
        if (CounterWords.Of(Counter) is null || Amount.SourceIn(writer) is not { } amount) return null;
        var kind = writer.Using("Majik.Core.Counters", PutCountersEffectFamily.SourceOf(Counter));
        var type = Type is { } t ? writer.Using("Majik.Core.Cards.Types", $", Type: CardType.{t}") : "";
        var subtype = Subtype is { } s ? writer.Using("Majik.Core.Cards.Types", $", Subtype: CardSubtype.{s}") : "";
        return $"new EntryCounterDef({kind}, {amount}{type}{subtype}{(ManaCostContainsX ? ", ManaCostContainsX: true" : "")})";
    }
}
