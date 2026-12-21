using Majik.Core.Abilities;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.Keywords;

/// <summary>CR 702.131b–d. A permanent can confer the city's blessing without using the stack.</summary>
internal static class AscendRules
{
    public const string Keyword = "Ascend";
    public const int Threshold = 10;

    public static bool IsMarker(IAbility ability) =>
        string.Equals(KeywordAbility.NameOf(ability), Keyword, StringComparison.OrdinalIgnoreCase);

    // An ordinary game never scans its battlefield for Ascend. The live layer
    // service arms its check when a marker, copy or actual grant can give it.
    public static bool CanGive(ContinuousEffect effect)
    {
        if (effect is not IDefinedEffect typed) return false;

        foreach (var part in typed.Def.Parts)
        {
            if (part is LayerPart.Abilities { Change: AbilityChange.AddAbilities addition })
            {
                foreach (var added in addition.Added)
                    if (IsKeyword(added)) return true;
            }
            else if (part is LayerPart.Copy copy)
            {
                foreach (var ability in copy.Spec.Values.Abilities)
                    if (IsKeyword(ability.Def)) return true;
            }
        }
        return false;
    }

    private static bool IsKeyword(AbilityDef ability) => ability is AbilityDef.Keyword keyword
        && string.Equals(keyword.Name, Keyword, StringComparison.OrdinalIgnoreCase);
}
