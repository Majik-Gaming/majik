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
        var services = context.Build.Services;
        var rule = new EntersAsCopy(
            new CopySources(ZoneType.Battlefield, CopyFrom.You, [new CopyKind(CardType.Creature)])
                { MinimumPower = MinimumPower },
            new CopyExceptions(AddSubtypes: [AddedSubtype], AddKeywords: [AddedKeyword.Name]));
        context.Replace(new EntersAsCopyReplacement(context.Card, rule, services.Effects, services.Replacements, Origin));
    }
}
