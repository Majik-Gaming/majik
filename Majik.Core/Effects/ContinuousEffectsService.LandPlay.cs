using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

internal sealed record LandPlayZoneRestriction(ZoneType Allowed) : RuleChange;

public sealed partial class ContinuousEffectsService
{
    private List<DefinedStaticEffect>? _landPlayRestrictions;

    private void NoteLandPlayRestriction(ContinuousEffect effect)
    {
        if (effect is DefinedStaticEffect { Layer: Layer.Rules } rule && DefinedEffects.RuleOf(rule) is LandPlayZoneRestriction)
            (_landPlayRestrictions ??= []).Add(rule);
    }

    private void ForgetLandPlayRestriction(ContinuousEffect effect)
    {
        if (effect is DefinedStaticEffect rule) _landPlayRestrictions?.Remove(rule);
    }

    // CR 101.2, 305.1. A permission to play from another zone cannot override a prohibition.
    internal bool ProhibitsLandPlayFrom(Player player, ZoneType from)
    {
        if (_landPlayRestrictions is not { } restrictions) return false;
        foreach (var effect in restrictions)
            if (effect.Anchor?.Controller == player
                && DefinedEffects.RuleOf(effect) is LandPlayZoneRestriction restriction
                && from != restriction.Allowed && IsInForce(effect))
                return true;
        return false;
    }
}
