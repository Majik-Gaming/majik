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

    // An opposing spell or ability that targets it, or an opposing spell whose group would take it off the battlefield. One that
    // resolves after the bot's own waiting return of the same permanent finds it gone (CR 400.7, 608.1), so a free activation is
    // made once and not again before it resolves.
    private static bool Threatened(GameContext ctx, Player self, Permanent permanent)
    {
        var stack = ctx.Stack.GetAll();
        for (var i = stack.Count - 1; i >= 0; i--)
        {
            var waiting = stack[i];
            if (ReferenceEquals(waiting.Controller, self))
            {
                if (Returns(ctx, waiting, permanent)) return false;
                continue;
            }
            foreach (var target in OntoTheStack.TargetsOf(waiting))
                if (ReferenceEquals(target, permanent)) return true;
            if (waiting is Spells.Spell spell && EffectOf(ctx, spell)?.Removes is { } group
                && group.Includes(permanent, spell.Controller)) return true;
        }
        return false;
    }

    // Whether the bot's own waiting object returns the permanent to hand.
    private static bool Returns(GameContext ctx, IStackObject waiting, Permanent permanent)
    {
        var effect = waiting switch
        {
            ActivatedAbility activation => EffectOf(activation),
            Spells.Spell spell => EffectOf(ctx, spell),
            _ => null,
        };
        return effect switch
        {
            EffectDef.ReturnSelfToOwnersHand => waiting is ActivatedAbility own && ReferenceEquals(own.Source, permanent),
            EffectDef.ReturnToOwnersHand { Who: Affected.Each group } => group.Includes(permanent, waiting.Controller),
            EffectDef.ReturnToOwnersHand => OntoTheStack.TargetsOf(waiting).Contains(permanent),
            _ => false,
        };
    }

    // An activation on the stack names the ability it came from; the record is that ability's.
    private static EffectDef? EffectOf(ActivatedAbility activation)
    {
        if (activation.Source is not Card source) return null;
        foreach (var ability in source.Abilities)
            if (ability is ActivatedAbility { Definition: ActivatedAbilityDef frame } printed && printed.Id == activation.ActivatedFromId)
                return frame.Effect;
        return null;
    }

    private static EffectDef? EffectOf(GameContext ctx, Spells.Spell spell) =>
        ctx.SpellDefinitions?.Invoke(spell.Card, spell.Controller)?.Effect;
}
