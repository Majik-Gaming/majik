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
/// </summary>
internal sealed class BotChoiceCircle(
    int step, ObjectRef source, Guid controller, Guid ability,
    Definitions.TriggeredAbilityDef? frame, Guid[][] targets, BotChoiceCircle? previous)
{
    private readonly int _step = step;
    private readonly ObjectRef _source = source;
    private readonly Guid _controller = controller;
    private readonly Guid _ability = ability;
    private readonly Definitions.TriggeredAbilityDef? _frame = frame;
    private readonly Guid[][] _targets = targets;
    private readonly BotChoiceCircle? _previous = previous;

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
        return new(game.Services.TurnState.ChoiceStep, entrant.Ref, controller.Id, Guid.Empty, null, [[copied]], previous);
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
        var targets = new Guid[held.Count][];
        var anyCard = false;
        for (var slot = 0; slot < held.Count; slot++)
        {
            targets[slot] = held[slot].Where(target => target.Object.HasValue)
                .Select(target => target.Object!.Value.CardId).ToArray();
            anyCard |= targets[slot].Length != 0;
        }
        return anyCard || cause.OptionalPrompt is not null
            ? new(step, source, cause.Controller.Id, cause.RegisteredOriginal.Id, cause.Program?.FiringFrame, targets, previous)
            : previous;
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
            if (node._source.CardId != source.CardId || node._source.Incarnation == source.Incarnation
                || node._controller != controller
                || (node._ability != ability && (frame is null || frame != node._frame))) continue;
            if (slot < 0 ? node._targets.Length == 0
                : slot < node._targets.Length && Array.IndexOf(node._targets[slot], target) >= 0)
                return true;
        }
        return false;
    }
}
