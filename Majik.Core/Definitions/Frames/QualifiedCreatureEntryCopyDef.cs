using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>CR 614.12, 707.5, 707.9. May copy a controlled creature with the given minimum power,
/// adding a subtype and keyword. The printed origin identifies the ability if its text is copied.</summary>
public sealed record QualifiedCreatureEntryCopyDef(
    string Origin, int MinimumPower, CardSubtype AddedSubtype, AbilityDef.Keyword AddedKeyword) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        if (AddedKeyword.Value is not null || !GrantedAbility.WorksFromItsMarker(AddedKeyword.Name))
            throw new NotSupportedException($"The copy exception requires a standalone keyword marker: {AddedKeyword.Name}.");
        // Keep the existing stored frame and proof key as a conversion to the shared frame.
        new EntersAsCopyDef(Origin, ZoneType.Battlefield, CopyFrom.You, Seq.Of(new CopyKind(CardType.Creature)),
            new CopyExceptionsDef(AddSubtypes: Seq.Of(AddedSubtype), AddKeywords: Seq.Of(AddedKeyword.Name)))
        { MinimumPower = MinimumPower }.Materialize(context);
    }
}
