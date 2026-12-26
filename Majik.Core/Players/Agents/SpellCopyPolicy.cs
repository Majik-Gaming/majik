using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

/// <summary>Which spell a bot copies, the rule both bots share. It reads the stack and the board every player sees. Every
/// target it holds back stays legal.</summary>
public static class SpellCopyPolicy
{
    // CR 115.5, 707.10: the copy does not exist yet, and it may target the spell it copies.
    private static readonly object NotYetMade = new();

    /// <summary>The spell of the pool to copy: the largest one whose copy has a use. A forced cast can still pick any legal
    /// target. Null for any other request.</summary>
    public static IReadOnlyList<object>? Pick(TargetRequest request, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(game);
        if (request is not { Effect: EffectDef.CopySpell, CopyRetarget: null }) return null;
        var target = request.LegalCandidates.Where(candidate => CanCopy(candidate, game))
            .MaxBy(candidate => (WorthCopying(candidate, game), Rules.SpellManaValue.Of((Spell)StackEntry.Unwrap(candidate))))
            ?? request.LegalCandidates.FirstOrDefault();
        return target is null ? [] : [target];
    }

    /// <summary>Whether a copy of <paramref name="candidate"/> would be made and could do something for the bot: a spell that
    /// harms its targets needs one of another player's that the original does not take already, and a spell that helps
    /// needs one of the bot's own (CR 707.10c). A spell without targets, or whose effect on them is not known, passes.</summary>
    internal static bool WorthCopying(object candidate, GameContext game)
    {
        if (!CanCopy(candidate, game)) return false;
        var spell = (Spell)StackEntry.Unwrap(candidate);
        if (spell.RetargetRequests is not { Count: > 0 } requests) return true;
        var held = spell.HeldTargetsForChange().Slots;
        var chooser = new TargetChooser(game.Self, spell.Card, SourceIsSpell: true, X: spell.ChosenX ?? 0)
            { Self = NotYetMade, SourceObject = spell.SourceObject };
        var targets = false;
        for (var slot = 0; slot < held.Count && slot < requests.Count; slot++)
        {
            if (held[slot].Count == 0) continue;
            if (requests[slot] is not { } request) return true;
            targets = true;
            var polarity = TargetEffect.OfSpell(spell.Card, request, slot, requests.Count).Polarity;
            if (polarity == TargetPolarity.Unknown) return true;
            var helps = polarity == TargetPolarity.Beneficial;
            if (TargetEvaluator.Candidates(request.Spec, game, chooser).Any(target =>
                    ReferenceEquals(ControllerOf(target), game.Self) == helps
                    && (helps || target is Player || !held[slot].Any(taken => taken.Names(target))))) return true;
        }
        return !targets;
    }

    private static bool CanCopy(object candidate, GameContext game) =>
        StackEntry.Unwrap(candidate) is Spell { CannotBeCopied: false } spell && !game.Stack.IsResolving(spell);

    private static Player? ControllerOf(object target) => StackEntry.Unwrap(target) switch
    {
        Player player => player,
        IStackObject item => item.Controller,
        Permanent permanent => permanent.Controller ?? permanent.Owner,
        ICard card => card.Owner,
        _ => null,
    };
}
