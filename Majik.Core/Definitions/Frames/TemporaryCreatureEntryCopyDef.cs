using Majik.Core.Effects;
using Majik.Core.Layers;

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

        var services = context.Build.Services;
        context.Replace(new EntersAsCopyReplacement(context.Card, EntersAsCopy.TemporaryCreature(AddedKeyword.Name),
            services.Effects, services.Replacements, Origin));
    }
}
