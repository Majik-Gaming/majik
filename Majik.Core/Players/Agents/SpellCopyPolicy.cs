using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

/// <summary>Which spell is worth copying or returning, using the stack and board every player sees.</summary>
public static partial class SpellCopyPolicy
{
    // CR 115.5, 707.10: the copy does not exist yet, and it may target the spell it copies.
    private static readonly object NotYetMade = new();

    /// <summary>Read from the instruction alone: the prompt carries the evaluated pool in place of the slot's selector.</summary>
    internal static StackTargetOperations? Of(EffectDef? effect, int slot) =>
        effect?.StackOperationsAt(slot) is { } operations and not StackTargetOperations.None ? operations : null;

    /// <summary>Rank a spell through the same forecast that judged the cast's aim.</summary>
    public static IReadOnlyList<object>? Choose(GameContext game, TargetRequest request)
    {
        if (request.CopyRetarget is { } retarget)
        {
            // The copy's card may be a bare print. A trigger that copies its own cast still names that cast (CR 608.2h).
            if (game.Stack.CurrentlyResolving is not TriggeredAbility { Firing.CastSpell: Spell original }
                || original.Card.Name != retarget.Card.Name) return null;
            if (TokenCopySlot(original, retarget.Slot)) return NewTokenTarget(request, retarget);
            if (retarget.Slot != 0 || RemovalRequest(original) is not { } removal) return null;
            var reserved = ReservedRemoval(game, original, removal);
            var (picked, gain) = BestRemoval(request.LegalCandidates, game.Self, reserved);
            var current = retarget.CurrentTargets.FirstOrDefault();
            var kept = current is not null && (reserved is not { } held || !held.Names(current))
                ? RemovalValue(current, game.Self) : 0;
            return picked is not null && gain > kept ? [picked] : [];
        }
        if (Of(request.Effect, request.RequirementIndex) is not { } operation)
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

    /// <summary>
    /// CR 603.7a, 608.2: the bot's own "when you next cast" sees no cast made while its spell is still on the stack.
    /// The instant or sorcery it is for waits until then, unless another player has answered above it.
    /// </summary>
    internal static bool WaitsForOwnSetup(GameContext game, ICard card)
    {
        if (game.Stack.IsEmpty || !Triggers.CastMatches(card, EffectDef.CopyNextInstantOrSorcery.CastFilter)) return false;
        foreach (var waiting in game.Stack.ObjectsTopFirst)
        {
            if (!ReferenceEquals(waiting.Controller, game.Self)) break;
            if (SetsUpNextCast(waiting, game)) return true;
        }
        return false;
    }

    internal static bool HasOwnSetup(GameContext game) =>
        game.Stack.ObjectsTopFirst.Any(item => ReferenceEquals(item.Controller, game.Self) && SetsUpNextCast(item, game));

    /// <summary>Whether this activation registers a copy of the next qualifying cast.</summary>
    public static bool IsNextCastCopyActivation(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.CopyNextInstantOrSorcery } };

    private static bool SetsUpNextCast(IStackObject item, GameContext game) => item switch
    {
        Spell spell => game.SpellDefinitions?.Invoke(spell.Card, game.Self)?.Effect is EffectDef.CopyNextInstantOrSorcery,
        StackActivation activation => IsNextCastCopyActivation(activation),
        _ => false,
    };

    /// <summary>
    /// CR 707.10c / 115.7 — new targets for a spell copy's slot, or none to
    /// keep the ones it has. A current target is replaced only by an offered
    /// candidate that scores strictly higher; a current target no longer
    /// offered is worth nothing. Nothing changes when the spell's text does not
    /// say whether it helps or harms.
    /// </summary>
    public static IReadOnlyList<object> Retarget(
        GameContext ctx, Player self, TargetRequest request, SpellCopyRetarget copy,
        Func<object, TargetEffect, double> scoreFor, out IReadOnlyList<(object candidate, double score)> scored)
    {
        var slot = request.PrintedSlot ?? copy.Slot;
        var effect = TargetEffect.OfSpell(copy.Card, request, slot, copy.SlotCount);
        // CR 707.10c, 608.2c. There is no cast in progress. Judge both the retained target and alternatives
        // by the copied mode, including any condition on the target.
        var (instruction, _) = TargetEffect.InstructionOf(request.Effect ?? TargetEffect.PrintedEffect(copy.Card), request, slot);
        var condition = (instruction as EffectDef.Conditional)?.Condition as ConditionDef.TargetIs;
        var doubling = DoubleCountersPolicy.Aimed(request, copy.Slot);
        if (doubling is null && effect.Polarity == TargetPolarity.Unknown)
        {
            scored = [];
            return [];
        }

        bool Offered(object o) => request.LegalCandidates.Any(c => ReferenceEquals(c, o));
        var onTheStack = ctx.Stack.GetAll().OfType<Spell>()
            .Where(spell => ReferenceEquals(spell.Controller, self) && spell.Card.Name == copy.Card.Name).ToArray();
        double Value(object o)
        {
            if (condition is not null && !condition.Admits(o, new LiveScope(null, self, self.Game?.Services.Effects), self))
                return 0;
            if (doubling is not null) return DoubleCountersPolicy.Value(o, self, doubling.Counter);
            var score = scoreFor(o, effect);
            return score > 0 && IsDealtWith(o, effect, onTheStack) ? 0 : score;
        }
        double Worth(object o)
        {
            if (!Offered(o)) return 0;
            var score = Value(o);
            // Damage of an unknown amount: no creature is known to be a better
            // target than the opponent's face (it may survive, X may be lethal).
            return effect.UnreadDamage && o is Player && score > 0 ? double.MaxValue : score;
        }

        scored = request.LegalCandidates
            .Select(c => (candidate: c, score: Value(c)))
            .OrderByDescending(s => s.score)
            .ToList();
        if (copy.SinglePosition)
        {
            var current = copy.CurrentTargets.FirstOrDefault();
            var retainedScore = current is null ? 0 : Value(current);
            if (effect.UnreadDamage && current is Player && retainedScore > 0) retainedScore = double.MaxValue;
            if (scored.Count == 0 || scored[0].score <= retainedScore) return Array.Empty<object>();
            return [scored[0].candidate];
        }

        var picks = copy.CurrentTargets.ToList();
        var changed = false;
        foreach (var (candidate, score) in scored)
        {
            if (picks.Count == 0) break;
            if (picks.Any(p => ReferenceEquals(p, candidate))) continue;
            var worst = Enumerable.Range(0, picks.Count).MinBy(i => Worth(picks[i]));
            if (score <= Worth(picks[worst])) break;
            picks[worst] = candidate;
            changed = true;
        }

        // The answer names the whole slot, so every target in it must be offered.
        if (!changed || !picks.All(Offered)) return Array.Empty<object>();
        return picks;
    }

    // The bot's own copies of the same spell waiting on the stack already do to the object all that this one would: a second
    // destruction, return or block restriction adds nothing, and damage adds nothing past what kills (CR 608.2b, 704.5g).
    // Another boost for a creature, more damage to a player and a second counter with a payment do add something.
    private static bool IsDealtWith(object candidate, TargetEffect effect, IReadOnlyList<Spell> onTheStack)
    {
        if (effect.Counters || effect.UnreadDamage || candidate is not ICard card
            || effect.Polarity == TargetPolarity.Beneficial && card is Permanent { IsPresentOnBattlefield: true })
            return false;
        var aimed = onTheStack.Count(spell => spell.ChosenTargets.Any(target => ReferenceEquals(target, candidate)));
        var each = Math.Max(effect.Damage, effect.Shrink);
        return aimed > 0 && (each == 0
            || card is Permanent creature && creature.IsEffectivelyCreature()
                && aimed * each >= creature.GetEffectiveToughness() - creature.MarkedDamage);
    }

    // The two demonstrate questions are asked while the same public trigger is resolving. The
    // original cast named by that firing is also available when it was countered (CR 608.2h).
    private static Spell? Demonstrating(GameContext? game) =>
        game?.Stack.CurrentlyResolving is TriggeredAbility { KeywordName: Demonstrate.Keyword, Firing.CastSpell: Spell spell }
            ? spell : null;

    /// <summary>Whether the free copy is worth the best reply of the least advantaged opponent.</summary>
    public static bool? AcceptDemonstrate(GameContext? game)
    {
        if (game is null || Demonstrating(game) is not { } spell) return null;
        var opponents = game.Opponents;
        if (RemovalRequest(spell) is { } removal)
        {
            var (_, gain) = BestRemoval(RemovalTargets(game, spell, removal, game.Self), game.Self,
                ReservedRemoval(game, spell, removal));
            return gain > 0 && RemovalRecipient(game, spell, removal, opponents, out var risk) is not null && gain > risk;
        }
        return opponents.Count > 0
            && BestToken(game, spell, game.Self) > opponents.Min(player => BestToken(game, spell, player));
    }

    /// <summary>Give the copy to the opponent who can gain least from it.</summary>
    public static IReadOnlyList<object>? ChooseDemonstrateOpponent(GameContext game, ChoiceRequest request)
    {
        if (request is not { Kind: ChoiceKind.PickOne, Candidates: { Count: > 0 } candidates }
            || Demonstrating(game) is not { } spell)
            return null;

        if (RemovalRequest(spell) is { } removal)
            return candidates.All(candidate => candidate is Player)
                && RemovalRecipient(game, spell, removal, candidates.Cast<Player>(), out _) is { } leastRisk
                ? [leastRisk] : null;

        Player? recipient = null;
        var leastBenefit = int.MaxValue;
        foreach (var candidate in candidates)
        {
            if (candidate is not Player opponent) return null;
            var benefit = BestToken(game, spell, opponent);
            if (recipient is not null && benefit >= leastBenefit) continue;
            recipient = opponent;
            leastBenefit = benefit;
        }
        return recipient is null ? null : [recipient];
    }

    // Read the spell instruction, not its name. Only forecast a payoff we can see on the public battlefield.
    private static bool TokenCopySlot(Spell spell, int slot) =>
        spell.Card is Card { PrintedDefinition.Faces: [{ Spell.Effect: EffectDef.CreateTokenCopies
            { Of: CopiedObject.Target target, Except: null } }] } && target.Slot == slot;

    private static int BestToken(GameContext game, Spell spell, Player controller)
    {
        if (spell.RetargetRequests is not [{ Spec.Filter: ZoneSelector { Zone: ZoneType.Battlefield } } request]
            || !TokenCopySlot(spell, 0)) return 0;
        var chooser = new TargetChooser(controller, spell.Card, SourceIsSpell: true, X: spell.ChosenX)
            { Self = NotYetMade, SourceObject = spell.SourceObject };
        var best = 0;
        foreach (var candidate in TargetEvaluator.Candidates(request.Spec, game, chooser))
            best = Math.Max(best, TokenValue(candidate));
        return best;
    }

    private static IReadOnlyList<object> NewTokenTarget(TargetRequest request, SpellCopyRetarget retarget)
    {
        var current = retarget.CurrentTargets.FirstOrDefault();
        var best = request.LegalCandidates.MaxBy(TokenValue);
        return best is not null && TokenValue(best) > TokenValue(current) ? [best] : [];
    }

    private static int TokenValue(object? target) => target is Permanent permanent
        ? Math.Max(Math.Max(1, CurrentCharacteristics.ManaValue(permanent)),
            CurrentCharacteristics.IsCreature(permanent) ? permanent.GetEffectivePower() : 0)
        : 0;

    private static bool IsOurs(object target, GameContext game) => target switch
    {
        Player player => ReferenceEquals(player, game.Self),
        ICard card => ReferenceEquals(card.Controller ?? card.Owner, game.Self),
        IStackObject entry => ReferenceEquals(entry.Controller, game.Self),
        _ => false,
    };
}
