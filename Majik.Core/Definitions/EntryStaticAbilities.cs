using System.Collections.Immutable;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>CR 614.12. The battlefield statics of a face and what they can write, compiled once for its entry.</summary>
internal sealed record EntryStaticAbilities(ImmutableArray<AbilityDef.Static> Abilities, CharacteristicSet Writes)
{
    internal static EntryStaticAbilities Of(Seq<AbilityDef> abilities)
    {
        ImmutableArray<AbilityDef.Static>.Builder? statics = null;
        var writes = CharacteristicSet.None;
        foreach (var ability in abilities)
        {
            if (ability is AbilityDef.Static own) Add(own);
            if (ability is not FrameDef frame) continue;
            foreach (var conditional in frame.EntryStatics) Add(conditional);
            if (frame.DefinesPower) writes |= CharacteristicSet.Power;
            if (frame.DefinesToughness) writes |= CharacteristicSet.Toughness;
        }
        return new(statics?.ToImmutable() ?? [], writes);

        void Add(AbilityDef.Static ability)
        {
            if (!ability.FunctionsWhileIn(ZoneType.Battlefield) || !CanReachSource(ability.Effect.Affects)) return;
            (statics ??= ImmutableArray.CreateBuilder<AbilityDef.Static>()).Add(ability);
            foreach (var part in ability.Effect.Parts)
                writes |= part.Changes;
        }
    }

    // Groups can include their source. A selector saying "other", or selecting a different zone, cannot.
    private static bool CanReachSource(Selector selector) => selector switch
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
    internal static AbilityDef.Static Conditional(ObjectFilter condition, Seq<AbilityDef> abilities, bool startsInType = false)
    {
        var grant = new LayerPart.Abilities(AbilityChange.Add([.. abilities]));
        return new(ContinuousEffectDef.Of(Selector.SourceMatching(condition),
            startsInType ? [new LayerPart.Type(TypeChange.Add()), grant] : [grant]));
    }
}
