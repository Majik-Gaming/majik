using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Keywords;

/// <summary>CR 701.60, 613.7. The designation grants both abilities at the time it is acquired.</summary>
internal static class SuspectAction
{
    private static readonly ContinuousEffectDef Grant = ContinuousEffectDef.Of(Selector.Source,
        new LayerPart.Abilities(AbilityChange.AddKeywords("Menace", CombatAbilities.CantBlock)));

    internal static bool Apply(Permanent permanent, ObjectRef subject)
    {
        if (permanent.Ref != subject || permanent is not { IsPresentOnBattlefield: true, IsSuspected: false }
            || !permanent.IsEffectivelyCreature() || permanent.ActiveEffects is not { } effects) return false;
        permanent.LiveState.IsSuspected = true;
        effects.Register(new DefinedEffect(Grant, Layer.Abilities, permanent));
        return true;
    }

    internal static void Clear(IReadOnlyList<object> group, ContinuousEffectsService effects)
    {
        // Resolve the recipients before dropping any grants (CR 608.2c).
        var cleared = new HashSet<Permanent>(ReferenceEqualityComparer.Instance);
        foreach (var item in group)
        {
            if (item is not Permanent { IsPresentOnBattlefield: true, IsSuspected: true } permanent) continue;
            permanent.LiveState.IsSuspected = false;
            cleared.Add(permanent);
        }
        using var together = effects.ChangeTogether();
        var registered = effects.RegisteredEffects;
        // Compare the definition by value: a copied game binds its own instance of it.
        for (var i = registered.Count - 1; cleared.Count > 0 && i >= 0; i--)
            if (registered[i] is DefinedEffect { Anchor: { } anchor } grant
                && grant.Def == Grant && cleared.Remove(anchor)) effects.Unregister(grant);
    }
}
