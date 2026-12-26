using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.Combat;

/// <summary>What a bot reads of a reselection (CR 508.7): the attacking creature and what it attacks now, null when the
/// planeswalker or battle it attacked has gone.</summary>
public sealed record AttackReselectionHint(Permanent Attacker, object? Current);

/// <summary>"You may reselect which player or permanent [an attacking creature] is attacking" (CR 508.7).</summary>
internal static class AttackReselection
{
    /// <summary>CR 508.7c — what <paramref name="combat"/>'s attacker may be moved to: the opponents of its controller,
    /// the planeswalkers they control and the battles they protect. No restriction, requirement or cost of the
    /// declaration applies (CR 508.7b).</summary>
    internal static IReadOnlyList<object> Choices(CombatState combat) =>
        CombatDeclarationRules.LegalDefenders(combat.AttackingPlayer, combat.Game.Players);

    /// <summary>Asks <paramref name="chooser"/>, who need not be the attacking player, and moves the attack. Declining,
    /// and choosing what it attacks already, change nothing; with nothing else to choose nobody is asked. A player who
    /// leaves while the question is open leaves at once (CR 104.3a): it is asked again of what is left, or not at all when
    /// the ability went with its controller (CR 800.4a).</summary>
    internal static async ValueTask OfferAsync(ResolutionContext ctx, Player chooser, Permanent creature)
    {
        if (CombatStatus.Of(chooser) is not { } combat) return;
        var attacker = creature.Ref;
        if (Question() is not { } request || ctx.DecisionsOf(chooser) is not { } decisions) return;

        var question = DeclarativeChoice.Of(chooser, ctx.Game?.AsSeenBy(chooser), request);
        var chosen = await decisions.Ask(question with
        {
            Context = ctx.ForObject(question.Context),
            RebuildAfterDeparture = original =>
                Question() is { } left ? (DeclarativeChoice)original with { Request = left } : null,
        }, ctx.Ct).ConfigureAwait(false);

        if (chosen is not [var to] || Question()?.Candidates?.Contains(to) != true
            || AttackTarget.From(to) is not { } target || !combat.Reselect(attacker, target)) return;
        combat.Game.Services.EventBus.Publish(new AttackTargetChangedEvent(creature, to));

        // Null when nothing can be chosen, now or since the question was put.
        ChoiceRequest? Question()
        {
            if (chooser.HasLost || !ReferenceEquals(CombatStatus.Of(chooser), combat) || creature.Ref != attacker
                || !combat.IsAttacking(creature)) return null;
            var current = combat.DefenderOf(creature);
            var choices = Choices(combat);
            if (choices.All(choice => ReferenceEquals(choice, current))) return null;
            var name = creature.IsFaceDown ? "the face-down creature" : creature.Name;
            return new ChoiceRequest(ChoiceKind.PickOne, $"Choose what {name} is attacking",
                Min: 0, Max: 1, Candidates: choices) { Reselects = new AttackReselectionHint(creature, current) };
        }
    }
}
