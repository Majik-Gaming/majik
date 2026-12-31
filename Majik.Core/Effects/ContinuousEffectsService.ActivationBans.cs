using Majik.Core.Cards;
using Majik.Core.Layers;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    private readonly record struct ActivationBan(ContinuousEffect Effect, Permanent? Only, bool ExcludesManaAbilities);

    // Every mana offer asks this. Index only live activation rules, and precompute the anchored recipients.
    private List<ActivationBan>? _activationBans;

    private void NoteActivationBan(ContinuousEffect effect)
    {
        if (effect is not IDefinedEffect data || DefinedEffects.RuleOf(effect) is not RuleChange.CantActivate rule) return;
        (_activationBans ??= []).Add(new(effect, AppliesOnlyToItsAnchor(effect, data) ? data.Anchor : null, rule.ExcludesManaAbilities));
    }

    private void ForgetActivationBan(ContinuousEffect effect)
    {
        if (_activationBans is not { } bans) return;
        for (var i = 0; i < bans.Count; i++)
        {
            if (!ReferenceEquals(bans[i].Effect, effect)) continue;
            bans.RemoveAt(i);
            return;
        }
    }

    /// <summary>CR 602.5, 605.1a, 606.3. A live rule can forbid activation of a permanent's abilities, including mana
    /// abilities unless the rule exempts them. The ban belongs to the source object, regardless of who would activate it.</summary>
    public bool HasActivationRestriction(Permanent permanent, bool isManaAbility = false)
    {
        if (_activationBans is not { Count: > 0 } bans || !permanent.IsPresentOnBattlefield) return false;
        foreach (var ban in bans)
        {
            if (isManaAbility && ban.ExcludesManaAbilities || ban.Only is { } only && only != permanent) continue;
            if (DefinedEffects.PicksAtDeclaration(ban.Effect, this, permanent) && IsInForce(ban.Effect)) return true;
        }
        return false;
    }
}
