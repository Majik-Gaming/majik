using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Rule 733.3. A choice can bring back the physical card that asked for it (rule 400.7).
/// Follow the firings caused by resolution, so two independently paid-for blinks do not count
/// as a circle. A new step or a new action that starts its own chain starts with no choices.
/// A choice made again adds no link, so a circle nobody can leave keeps the chain of its first round.
/// </summary>
internal sealed class BotChoiceCircle(
    int step, ObjectRef source, Guid controller, Guid ability,
    Definitions.TriggeredAbilityDef? frame, ImmutableArray<ImmutableArray<Guid>> targets, BotChoiceCircle? previous)
{
    private readonly int _step = step;
    private readonly ObjectRef _source = source;
    private readonly Guid _controller = controller;
    private readonly Guid _ability = ability;
    private readonly Definitions.TriggeredAbilityDef? _frame = frame;
    private readonly ImmutableArray<ImmutableArray<Guid>> _targets = targets;
    private readonly BotChoiceCircle? _previous = previous;
    private readonly int _length = (previous?._length ?? 0) + 1;

    // Far more different choices than a circle at one table has. It bounds the walk over an honest long chain.
    internal const int MaxLength = 256;

    internal int Length => _length;

    // The immutable chain contains identifiers and definition data. A fork can share it.
    internal static BotChoiceCircle? FromResolution(TriggeredAbility firing, GameEvent occurrence)
    {
        if (firing.Controller.Game is not { } game || occurrence is CardMovedEvent { IsReversal: true })
            return null;

        // Start tracking when a resolution moves a battlefield object, then keep the chain
        // across its consequences (including a return ability with no choice of its own).
        var move = occurrence as CardMovedEvent;
        var previous = ParentOf(game, move is { LeavesBattlefield: true } or { ToZone: ZoneType.Battlefield });
        if (move is not { FromZone: not ZoneType.Battlefield, ToZone: ZoneType.Battlefield, ArrivedCard: Permanent entrant }
            || entrant.Controller is not { } controller
            || entrant.ActiveEffects is not { HasRegisteredCopyEffect: true } effects
            || Effects.CopyGifts.Latest(effects, entrant)?.Copy?.EntryCopyChoice is not { } copied)
            return previous;
        return With(previous, game.Services.TurnState.ChoiceStep, entrant.Ref, controller.Id, Guid.Empty, null, [[copied]]);
    }

    private static BotChoiceCircle? ParentOf(Game.Game game, bool battlefieldMove)
    {
        if (game.Services.Stack.CurrentlyResolving is not TriggeredAbility cause) return null;
        var step = game.Services.TurnState.ChoiceStep;
        var previous = cause.Firing.ChoiceCircle;
        if (previous?._step != step) previous = null;
        if (!battlefieldMove && previous is null) return null;

        if (cause.SourceObject is not { } source || cause.IsStackCopy) return previous;
        var held = cause.HeldTargetsForChange.Slots;
        if (held.Count == 0 && cause.OptionalPrompt is null) return previous;
        var targets = ImmutableArray.CreateBuilder<ImmutableArray<Guid>>(held.Count);
        var anyCard = false;
        for (var slot = 0; slot < held.Count; slot++)
        {
            ImmutableArray<Guid> cards = [.. held[slot].Where(target => target.Object.HasValue)
                .Select(target => target.Object!.Value.CardId)];
            anyCard |= cards.Length != 0;
            targets.Add(cards);
        }
        return anyCard || cause.OptionalPrompt is not null
            ? With(previous, step, source, cause.Controller.Id, cause.RegisteredOriginal.Id, cause.Program?.FiringFrame,
                targets.MoveToImmutable())
            : previous;
    }

    private static BotChoiceCircle? With(BotChoiceCircle? previous, int step, ObjectRef source, Guid controller,
        Guid ability, Definitions.TriggeredAbilityDef? frame, ImmutableArray<ImmutableArray<Guid>> targets)
    {
        if (previous?._length >= MaxLength) return previous;
        // The link already there answers for every later object of the card too (rule 400.7).
        for (var node = previous; node is not null; node = node._previous)
            if (node.IsChoiceOf(source, controller, ability, frame) && SameTargets(node._targets, targets)) return previous;
        return new(step, source, controller, ability, frame, targets, previous);
    }

    private bool IsChoiceOf(ObjectRef source, Guid controller, Guid ability, Definitions.TriggeredAbilityDef? frame) =>
        _source.CardId == source.CardId && _controller == controller
        && (_ability == ability || (frame is not null && frame == _frame));

    private static bool SameTargets(ImmutableArray<ImmutableArray<Guid>> one, ImmutableArray<ImmutableArray<Guid>> other)
    {
        if (one.Length != other.Length) return false;
        for (var slot = 0; slot < one.Length; slot++)
            if (!one[slot].AsSpan().SequenceEqual(other[slot].AsSpan())) return false;
        return true;
    }

    /// <summary>Give both rankings the unused legal candidates when the circle leaves enough of them.</summary>
    internal static TargetRequest BeforeTargets(ChooseTargets question)
    {
        var request = question.Request;
        if (question.Terms?.Chooser.Self is not TriggeredAbility { Firing.ChoiceCircle: not null } firing
            || request.LegalCandidates.Count <= request.MinTargets)
            return request;

        var slot = question.AnnouncedSlot;
        List<object>? remaining = null;
        for (var i = 0; i < request.LegalCandidates.Count; i++)
        {
            var candidate = request.LegalCandidates[i];
            if (candidate is Card card && Repeated(firing, slot, card.Ref.CardId))
            {
                if (remaining is null)
                {
                    remaining = new(request.LegalCandidates.Count - 1);
                    for (var earlier = 0; earlier < i; earlier++) remaining.Add(request.LegalCandidates[earlier]);
                }
            }
            else remaining?.Add(candidate);
        }

        if (remaining is null) return request;
        // Keep enough of the old pool for requirements that need several targets together.
        for (var i = 0; ChooseTargets.TogetherLegal(remaining, request.Description).Count < request.MinTargets
            && i < request.LegalCandidates.Count; i++)
        {
            var candidate = request.LegalCandidates[i];
            if (candidate is Card card && Repeated(firing, slot, card.Ref.CardId)) remaining.Add(candidate);
        }
        return remaining.Count < request.LegalCandidates.Count
            ? request.WithCandidates(remaining) with { CandidatesSynthesized = false }
            : request;
    }

    /// <summary>Rule 707.5. The copy selection is part of the same entry that may start another round.</summary>
    internal static IReadOnlyList<ICard> BeforeEntryCopy(
        ChooseOne<ICard> question, Effects.EntersAsCopyReplacement.CopyChoices candidates)
    {
        if (question.For.Game is not { } game
            || game.Services.Stack.CurrentlyResolving is not TriggeredAbility { Firing.ChoiceCircle: { } history })
            return candidates;
        var source = candidates.Entrant.Ref;
        var controller = question.For.Id;
        var step = game.Services.TurnState.ChoiceStep;
        List<ICard>? remaining = null;
        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            if (candidate is Card card && Repeated(history, step, source, controller, Guid.Empty, null, 0, card.Ref.CardId))
            {
                if (remaining is null)
                {
                    remaining = new(candidates.Count - 1);
                    for (var earlier = 0; earlier < i; earlier++) remaining.Add(candidates[earlier]);
                }
            }
            else remaining?.Add(candidate);
        }
        return remaining is null ? candidates : remaining;
    }

    /// <summary>Rule 603.5. The targets of a “may” trigger are still announced. Decline at resolution if they repeat it.</summary>
    internal static bool Decline(TriggeredAbility firing, IReadOnlyList<IReadOnlyList<object>> targets)
    {
        if (firing.Firing.ChoiceCircle is null) return false;
        if (targets.Count == 0) return Repeated(firing, -1, default);
        var named = false;
        for (var slot = 0; slot < targets.Count; slot++)
        {
            foreach (var target in targets[slot])
            {
                if (target is not Card card || !Repeated(firing, slot, card.Ref.CardId)) return false;
                named = true;
            }
        }
        return named;
    }

    private static bool Repeated(TriggeredAbility firing, int slot, Guid target)
    {
        if (firing.SourceObject is not { } source || firing.IsStackCopy
            || firing.Controller.Game is not { } game) return false;
        return Repeated(firing.Firing.ChoiceCircle, game.Services.TurnState.ChoiceStep, source,
            firing.Controller.Id, firing.RegisteredOriginal.Id, firing.Program?.FiringFrame, slot, target);
    }

    private static bool Repeated(BotChoiceCircle? history, int step, ObjectRef source, Guid controller,
        Guid ability, Definitions.TriggeredAbilityDef? frame, int slot, Guid target)
    {
        for (var node = history; node is not null && node._step == step; node = node._previous)
        {
            if (node._source.Incarnation == source.Incarnation
                || !node.IsChoiceOf(source, controller, ability, frame)) continue;
            if (slot < 0 ? node._targets.Length == 0
                : slot < node._targets.Length && node._targets[slot].Contains(target))
                return true;
        }
        return false;
    }
}
