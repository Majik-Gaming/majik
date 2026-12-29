using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The readings of a copy that more than one frame shares (#6085, PR B). A reading only one frame uses lives in that
/// frame's own file. Each reading observes effects or abilities bound to the copy.</summary>
internal static class CopyReadings
{
    /// <summary>The activated abilities the copy has as its own (CR 707.2), by the definition each carries. An equip ability is its
    /// own type and is read by its own frame.</summary>
    internal static readonly CopyReading OwnActivatedAbilities = new("its own activated abilities",
        (copy, _) => copy.Abilities.OfType<ActivatedAbility>()
            .Where(a => a is not EquipActivatedAbility && ReferenceEquals(a.Source, copy)).Select(a => (object?)a.Definition));

    /// <summary>The copy's own triggers, in frame order (CR 707.2). Chapter and mana triggers have their own readings.</summary>
    internal static readonly CopyReading OwnTriggeredAbilities = new("its own triggered abilities",
        (copy, _) => copy.Abilities.OfType<TriggeredAbility>()
            .Where(ability => (ability.KeywordName is null || ability.Program is TriggerProgram.FrameProgram)
                && ability.Condition is not Majik.Core.CardData.Sagas.SagaChapter
                && ReferenceEquals(ability.Source, copy)
                && ability is not TappedForManaAbility
                // CR 201.5a: an ability that names its granter was given by another object.
                && (ability.Program as TriggerProgram.FrameProgram)?.Granter is null)
            .Select(TriggerFrame));

    internal static object? TriggerFrame(TriggeredAbility ability) => (ability.Program as TriggerProgram.FrameProgram)?.Frame;

    /// <summary>The abilities the copy grants, as live layer-6 effects anchored on it (CR 611.3a, 613.1f): the definition of each
    /// granted ability.</summary>
    internal static readonly CopyReading LiveAbilityGrants = new("its live grants of abilities",
        (copy, _) => copy.ActiveEffects!.RegisteredEffects.OfType<DefinedStaticEffect>()
            .Where(effect => ReferenceEquals(effect.Anchor, copy) && effect.Layer == Layer.Abilities && effect.IsLive())
            .Select(effect => (object?)effect.Grant?.Ability.Def));

    /// <summary>The copy's own rules effects (CR 613.11). An attachment rule waits while its
    /// legal graveyard host is absent from the battlefield (CR 303.4, 611.3).</summary>
    internal static readonly CopyReading LiveRuleEffects = new("its bound effects on the rules",
        (copy, face) => copy.ActiveEffects!.RegisteredEffects
            .Where(effect => effect.Layer == Layer.Rules && ObservesRule(effect, copy))
            .OfType<IDefinedEffect>()
            .Where(effect => ReferenceEquals(effect.Anchor, copy)
                && !face.Abilities.OfType<AbilityDef.Static>().Any(fixedAbility => effect.Def.Equals(fixedAbility.Effect)))
            .Select(effect => (object?)effect.Def));

    private static bool ObservesRule(ContinuousEffect effect, Permanent copy) =>
        effect is DefinedStaticEffect { Def.Affects: AttachedToSelector }
        && copy.AttachedTo is { Zone: ZoneType.Graveyard } graveyardHost && AuraEnchant.CanEnchant(copy, graveyardHost)
            ? copy.IsPresentOnBattlefield && effect.HasCurrentObjectsAndAbility() && !effect.IsLive()
            : effect.IsLive();
}
