using System.Collections.Immutable;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>CR 614.12. The battlefield statics of a face and what they can write, compiled once for its entry.</summary>
internal sealed record EntryStaticAbilities(ImmutableArray<AbilityDef.Static> Abilities, CharacteristicSet Writes, bool DefinesSize)
{
    /// <summary>Whether one of them can take toughness from its own source ("gets -X/-X, where X is ...").</summary>
    internal bool LowersToughness { get; } = Changes(Abilities).Any(static delta => delta.Toughness?.CanBeNegative == true);

    /// <summary>Whether the size is counted: a power or toughness of "*", or an own bonus or loss that is no fixed number.</summary>
    internal bool CountsItsSize { get; } = DefinesSize || Changes(Abilities).Any(static delta =>
        delta.Power is { Fixed: null } || delta.Toughness is { Fixed: null } || delta.Toughness?.CanBeNegative == true);

    private static IEnumerable<PtFormula> Changes(ImmutableArray<AbilityDef.Static> abilities) =>
        abilities.SelectMany(static ability => ability.Effect.Parts).OfType<LayerPart.PtModify>().Select(static part => part.Delta);

    internal static EntryStaticAbilities Of(Seq<AbilityDef> abilities)
    {
        ImmutableArray<AbilityDef.Static>.Builder? statics = null;
        var writes = CharacteristicSet.None;
        var definesSize = false;
        foreach (var ability in abilities)
        {
            if (ability is AbilityDef.Static own) Add(own);
            if (ability is not FrameDef frame) continue;
            foreach (var conditional in frame.EntryStatics) Add(conditional);
            definesSize |= frame.DefinesPower || frame.DefinesToughness;
            if (frame.DefinesPower) writes |= CharacteristicSet.Power;
            if (frame.DefinesToughness) writes |= CharacteristicSet.Toughness;
        }
        return new(statics?.ToImmutable() ?? [], writes, definesSize);

        void Add(AbilityDef.Static ability)
        {
            if (!ability.FunctionsWhileIn(ZoneType.Battlefield) || !CanReachSource(ability.Effect.Affects)) return;
            (statics ??= ImmutableArray.CreateBuilder<AbilityDef.Static>()).Add(ability);
            writes |= WritesOf(ability);
        }

        static CharacteristicSet WritesOf(AbilityDef.Static ability)
        {
            var writes = CharacteristicSet.None;
            foreach (var part in ability.Effect.Parts)
            {
                writes |= part.Changes;
                if (part is not LayerPart.Abilities { Change: AbilityChange.AddAbilities added }) continue;
                foreach (var child in added.Added)
                    if (child is AbilityDef.Static nested) writes |= WritesOf(nested);
            }
            return writes;
        }
    }

    internal bool GrantsKeyword(string keyword)
    {
        foreach (var ability in Abilities)
            if (Grants(ability, keyword)) return true;
        return false;

        static bool Grants(AbilityDef.Static ability, string keyword)
        {
            foreach (var part in ability.Effect.Parts)
            {
                if (part is not LayerPart.Abilities { Change: AbilityChange.AddAbilities added }) continue;
                foreach (var child in added.Added)
                    if (child is AbilityDef.Keyword named && string.Equals(named.Name, keyword, StringComparison.OrdinalIgnoreCase)
                        || child is AbilityDef.Static nested && Grants(nested, keyword))
                        return true;
            }
            return false;
        }
    }

    // Groups can include their source. A selector saying "other", or selecting a different zone, cannot.
    internal static bool CanReachSource(Selector selector) => selector switch
    {
        ZoneSelector { Zone: ZoneType.Battlefield } group => CanIncludeSource(group.Filter),
        ZoneSelector => false,
        AttachedToSelector => false,
        _ => true,
    };

    private static bool CanIncludeSource(ObjectFilter filter) => filter switch
    {
        ObjectFilter.NotTheSource => false,
        ObjectFilter.And(var left, var right) => CanIncludeSource(left) && CanIncludeSource(right),
        ObjectFilter.Or(var left, var right) => CanIncludeSource(left) || CanIncludeSource(right),
        _ => true,
    };

    // CR 613.6, 702.178, 722.2. A conditional section grants its abilities at the layer the printed effect starts.
    internal static AbilityDef.Static Conditional(ObjectFilter condition, Seq<AbilityDef> abilities,
        bool startsInType = false, PtFormula? size = null)
    {
        var parts = new List<LayerPart>(3);
        if (startsInType) parts.Add(new LayerPart.Type(TypeChange.Add()));
        if (abilities.Count > 0 || size is null)
            parts.Add(new LayerPart.Abilities(AbilityChange.Add([.. abilities.SelectMany(WithStatics)])));
        if (size is not null) parts.Add(new LayerPart.PtSet(size));
        return new(ContinuousEffectDef.Of(Selector.SourceMatching(condition), [.. parts]));

        static IEnumerable<AbilityDef> WithStatics(AbilityDef ability)
        {
            yield return ability;
            if (ability is FrameDef frame)
                foreach (var nested in frame.EntryStatics) yield return nested;
        }
    }
}
