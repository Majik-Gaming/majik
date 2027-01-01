using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>
/// An optional copy of any battlefield creature, with a printed keyword exception and a duration
/// until end of turn (CR 614.12, 707.5, 707.9). The text's owner identifies the replacement across copies.
/// </summary>
public sealed record TemporaryCreatureEntryCopyDef(string Origin, AbilityDef.Keyword AddedKeyword) : FrameDef
{
    internal override void Materialize(FrameBuildContext context)
    {
        if (AddedKeyword.Value is not null || !GrantedAbility.WorksFromItsMarker(AddedKeyword.Name))
            throw new NotSupportedException($"The copy exception requires a standalone keyword marker: {AddedKeyword.Name}.");

        // Keep the existing stored frame and proof key as a conversion to the shared frame.
        new EntersAsCopyDef(Origin, ZoneType.Battlefield, CopyFrom.Anyone, Seq.Of(new CopyKind(CardType.Creature)),
            new CopyExceptionsDef(AddKeywords: Seq.Of(AddedKeyword.Name)))
        { UntilEndOfTurn = true }.Materialize(context);
    }
}
