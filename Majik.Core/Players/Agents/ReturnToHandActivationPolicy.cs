using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Stack;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one rule for an activated ability that returns a permanent to its owner's hand (CR 400.3). Returning one's own
/// permanent gives up its place on the battlefield, so an ability that could only do that is held until the permanent is
/// about to be lost anyway (CR 400.7: the card in hand is kept). One that can take another player's permanent is left to
/// the usual scoring. Not a rule of the game: activating stays legal (CR 602.2), only the bot does not propose it.
/// </summary>
public static class ReturnToHandActivationPolicy
{
    /// <summary>Whether <paramref name="self"/> should activate <paramref name="ability"/> now. Abilities this policy does not
    /// judge return true.</summary>
    public static bool WorthActivating(ActivatedAbility ability, Player self, GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(ctx);
        if (ability.Definition is not ActivatedAbilityDef frame) return true;
        if (frame.Effect is EffectDef.ReturnSelfToOwnersHand)
            return ability.Source is Permanent source && Threatened(ctx, self, source);
        if (frame.Effect is not EffectDef.ReturnToOwnersHand { Who: Affected.Target }) return true;
        if (ActivationTargetPreview.Single(ability, ctx, self.Game?.Services.Effects) is not { } prompt) return true;
        var candidates = 0;
        var saved = 0;
        foreach (var candidate in prompt.LegalCandidates)
        {
            if (candidate is not Permanent permanent) continue;
            if (!ReferenceEquals(permanent.Controller, self)) return true;
            candidates++;
            if (Threatened(ctx, self, permanent)) saved++;
        }
        // The bot's own only: every one it could be made to choose is about to be lost.
        return candidates > 0 && saved == candidates;
    }

    // An opposing spell or ability that targets it, or an opposing spell whose group would take it off the battlefield.
    private static bool Threatened(GameContext ctx, Player self, Permanent permanent)
    {
        foreach (var waiting in ctx.Stack.GetAll())
        {
            if (ReferenceEquals(waiting.Controller, self)) continue;
            foreach (var target in OntoTheStack.TargetsOf(waiting))
                if (ReferenceEquals(target, permanent)) return true;
            if (waiting is Spells.Spell spell
                && ctx.SpellDefinitions?.Invoke(spell.Card, spell.Controller)?.Effect?.Removes is { } group
                && group.Includes(permanent, spell.Controller)) return true;
        }
        return false;
    }
}
