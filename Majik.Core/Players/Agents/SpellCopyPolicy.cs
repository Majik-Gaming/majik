using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

/// <summary>Which spell is worth a bot's copy: what the forecast of a cast's aim (<see cref="AimedByXPolicy"/>) asks about
/// a target of a copy instruction. It reads the stack and the board every player sees.</summary>
public static class SpellCopyPolicy
{
    // CR 115.5, 707.10: the copy does not exist yet, and it may target the spell it copies.
    private static readonly object NotYetMade = new();

    /// <summary>The largest spell of a copy instruction's pool; null for any other request.</summary>
    public static IReadOnlyList<object>? Largest(TargetRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request is not { Effect: EffectDef.CopySpell, CopyRetarget: null }) return null;
        return request.LegalCandidates.MaxBy(candidate =>
            StackEntry.Unwrap(candidate) is Spell spell ? Rules.SpellManaValue.Of(spell) : -1) is { } target ? [target] : [];
    }

    /// <summary>Whether every spell the instruction must name has a worthwhile choice.</summary>
    internal static bool HasAim(GameContext game, ICard card, SpellDefinition definition)
    {
        var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true);
        return definition.TargetRequests.All(request => request.MinTargets == 0
            || TargetEvaluator.Candidates(request.Spec, game, chooser).Any(candidate => WorthCopying(candidate, game)));
    }

    /// <summary>Whether a copy of <paramref name="candidate"/> would be made and could do something for the bot: a spell that
    /// harms its targets needs one of another player's that the original does not take already, and a spell that helps
    /// needs one of the bot's own (CR 707.10c). A spell without targets, or whose effect on them is not known, passes.</summary>
    internal static bool WorthCopying(object candidate, GameContext game)
    {
        if (StackEntry.Unwrap(candidate) is not Spell { CannotBeCopied: false } spell || game.Stack.IsResolving(spell)) return false;
        if (spell.RetargetRequests is not { Count: > 0 } requests) return true;
        var held = spell.HeldTargetsForChange().Slots;
        var chooser = new TargetChooser(game.Self, spell.Card, SourceIsSpell: true, X: spell.ChosenX ?? 0)
            { Self = NotYetMade, SourceObject = spell.SourceObject };
        var targets = false;
        for (var slot = 0; slot < held.Count && slot < requests.Count; slot++)
        {
            var taken = held[slot];
            if (taken.Count == 0) continue;
            if (requests[slot] is not { } request) return true;
            targets = true;
            // A copy instruction on the stack is Unknown, so the question never comes back to the spells it could copy.
            var effect = TargetEffect.OfSpell(spell.Card, request, slot, requests.Count);
            if (effect.Polarity == TargetPolarity.Unknown) return true;
            if (TargetEvaluator.Candidates(request.Spec, game, chooser).Any(target =>
                    AimedByXPolicy.Worthwhile(target, request, effect, request.Effect, game)
                    && (effect.Polarity == TargetPolarity.Beneficial || target is Player
                        || !taken.Any(earlier => earlier.Names(target))))) return true;
        }
        return !targets;
    }
}
