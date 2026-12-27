using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

/// <summary>Which spell is worth copying or returning, using the stack and board every player sees.</summary>
public static class SpellCopyPolicy
{
    // CR 115.5, 707.10: the copy does not exist yet, and it may target the spell it copies.
    private static readonly object NotYetMade = new();

    /// <summary>Read from the instruction alone: the prompt carries the evaluated pool in place of the slot's selector.</summary>
    internal static StackTargetOperations? Of(EffectDef? effect, int slot) =>
        effect?.StackOperationsAt(slot) is { } operations and not StackTargetOperations.None ? operations : null;

    /// <summary>Rank a spell through the same forecast that judged the cast's aim.</summary>
    public static IReadOnlyList<object>? Choose(GameContext game, TargetRequest request)
    {
        if (request.CopyRetarget is not null || Of(request.Effect, request.RequirementIndex) is not { } operation)
            return null;
        return request.LegalCandidates.MaxBy(candidate =>
        {
            if (candidate is Permanent permanent && operation == StackTargetOperations.Return)
                return Returned(permanent.Controller, LostToHand(permanent));
            if (StackEntry.Unwrap(candidate) is not Spell spell) return -1L;
            var value = Rules.SpellManaValue.Of(spell);
            if (operation == StackTargetOperations.Copy) return value;
            if (ReferenceEquals(spell.Controller, game.Self))
                return operation == StackTargetOperations.Return ? Returned(spell.Controller, value) : value;
            // Denying a spell aimed at this seat wins a tie against a spell it could reuse.
            return (long)value + (spell.ChosenTargets.Any(target => IsOurs(target, game)) ? 1 : 0);
        }) is { } target ? [target] : [];

        // A trigger that must name something (CR 603.3d) takes the least of the bot's own when nobody else has anything.
        long Returned(Player? controller, int worth) => ReferenceEquals(controller, game.Self) ? -1L - worth : worth;
    }

    // A returned token ceases to exist (CR 111.7), which its mana value of 0 does not say.
    private static int LostToHand(Permanent permanent)
    {
        var value = CurrentCharacteristics.ManaValue(permanent);
        return permanent.IsToken ? Math.Max(value, Math.Max(1, CurrentCharacteristics.IsCreature(permanent) ? permanent.GetEffectivePower() : 0)) : value;
    }

    /// <summary>Whether every spell the instruction must name has a worthwhile choice.</summary>
    internal static bool HasAim(GameContext game, ICard card, SpellDefinition definition)
    {
        for (var slot = 0; slot < definition.TargetRequests.Count; slot++)
        {
            var request = definition.TargetRequests[slot];
            if (request.MinTargets == 0 || Of(definition.Effect, slot) is not { } operation) continue;
            var chooser = new TargetChooser(game.Self, card, SourceIsSpell: true);
            if (!TargetEvaluator.Candidates(request.Spec, game, chooser).Any(candidate => Worthwhile(candidate, operation, game)))
                return false;
        }
        return true;
    }

    internal static bool Worthwhile(object candidate, StackTargetOperations operation, GameContext game)
    {
        if (candidate is Permanent permanent && operation == StackTargetOperations.Return)
            return !ReferenceEquals(permanent.Controller, game.Self);
        if (StackEntry.Unwrap(candidate) is not Spell spell || game.Stack.IsResolving(spell)) return false;
        var opposing = !ReferenceEquals(spell.Controller, game.Self);
        if (operation == StackTargetOperations.Return) return opposing;
        if (spell.CannotBeCopied) return opposing && operation == StackTargetOperations.CopyAndReturn;
        // Returning one's own spell is useful if its card will actually be available to cast again.
        if (operation == StackTargetOperations.CopyAndReturn && !opposing
            && (SpellStackExit.Destination(spell, StackExitKind.Returned, ZoneType.Hand) != ZoneType.Hand
                || !ReferenceEquals(spell.Card.Owner, game.Self))) return false;
        if (spell.RetargetRequests is not { Count: > 0 } requests) return true;
        // CR 109.5, 707.10: the bot's copy names the bot's opponents.
        if (spell.TargetSeats is { } seats) requests = seats.ForCopyOf(game.Self).Seat(requests);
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
            var effect = TargetEffect.OfSpell(spell.Card, request, request.PrintedSlot ?? slot, requests.Count);
            if (effect.Polarity == TargetPolarity.Unknown) return true;
            if (TargetEvaluator.Candidates(request.Spec, game, chooser).Any(target =>
                    AimedByXPolicy.Worthwhile(target, request, effect, request.Effect, game)
                    && (operation == StackTargetOperations.CopyAndReturn || effect.Polarity == TargetPolarity.Beneficial || target is Player
                        || !taken.Any(earlier => earlier.Names(target))))) return true;
        }
        return !targets;
    }

    private static bool IsOurs(object target, GameContext game) => target switch
    {
        Player player => ReferenceEquals(player, game.Self),
        ICard card => ReferenceEquals(card.Controller ?? card.Owner, game.Self),
        IStackObject entry => ReferenceEquals(entry.Controller, game.Self),
        _ => false,
    };
}
