using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Simulation;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The readings of a copy that more than one frame shares (#6085, PR B). A reading only one frame uses lives in that
/// frame's own file. A reading is the effect of the copy's own: an effect or ability of another source is not read, and nor is
/// one an <see cref="AbilityDef.Static"/> of the face made (the guard checks those apart).</summary>
internal static class CopyReadings
{
    /// <summary>The activated abilities the copy has as its own (CR 707.2), by the definition each carries. An equip ability is its
    /// own type and is read by its own frame.</summary>
    internal static readonly CopyReading OwnActivatedAbilities = new("its own activated abilities",
        (copy, _) => copy.Abilities.OfType<ActivatedAbility>()
            .Where(a => a is not EquipActivatedAbility && ReferenceEquals(a.Source, copy)).Select(a => (object?)a.Definition));

    /// <summary>The abilities the copy grants, as live layer-6 effects anchored on it (CR 611.3a, 613.1f): the definition of each
    /// granted ability.</summary>
    internal static readonly CopyReading LiveAbilityGrants = new("its live grants of abilities",
        (copy, face) => LiveEffects(copy, face, Layer.Abilities).Select(effect => (object?)effect.Grant?.Ability.Def));

    /// <summary>The effects on the rules (CR 613.11) the copy has, live and anchored on it: the definition of each.</summary>
    internal static readonly CopyReading LiveRuleEffects = new("its live effects on the rules",
        (copy, face) => LiveEffects(copy, face, Layer.Rules).Select(effect => (object?)effect.Def));

    private static IEnumerable<DefinedStaticEffect> LiveEffects(Permanent copy, FaceDef face, Layer layer) =>
        copy.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>()
            .Where(effect => ReferenceEquals(effect.Anchor, copy) && effect.Layer == layer && effect.IsLive()
                && !face.Abilities.OfType<AbilityDef.Static>().Any(fixedAbility => effect.Def.Equals(fixedAbility.Effect)));
}
