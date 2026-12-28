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
    /// <summary>CR 508.7c — the opponents of the attacker's controller, their planeswalkers and battles they protect.
    /// Restrictions, requirements and costs of declaring an attack do not apply (CR 508.7b).</summary>
    internal static IReadOnlyList<object> Choices(CombatState combat)
    {
        var attacker = combat.AttackingPlayer;
        var defenders = CombatDeclarationRules.LegalDefenders(attacker, combat.Game.Players);
        return combat.Game.TeamsByPlayer is null ? defenders : defenders.Where(candidate =>
            CreatureAttacksEvent.DefendingPlayerOf(candidate) is { } defender
            && combat.Game.AreOpponents(attacker.Id, defender.Id)).ToArray();
    }

    internal readonly record struct Candidate(Permanent Card, ObjectRef Reference, int AttackIndex = -1);

    /// <summary>One resolving instruction. What it affects is snapshotted once (CR 400.7, 608.2b); each choice is asked
    /// against the current game. A departure can rebuild it, or stop it when its chooser left (CR 800.4a).</summary>
    internal sealed class Offers(CombatState combat, Player chooser)
    {
        private IReadOnlyList<object>? _choices;
        private long _generation;

        private IReadOnlyList<object> Defenders
        {
            get
            {
                var generation = combat.Game.Services.Effects.Generation;
                if (_choices is not null && _generation == generation) return _choices;
                _generation = generation;
                return _choices = Choices(combat);
            }
        }

        internal IReadOnlyList<Candidate> AllAttackers()
        {
            var attacks = combat.AttackRecords;
            if (attacks.Count == 0 || Defenders.Count == 0) return [];
            if (Defenders is [var only] && AttackTarget.From(only) is { } sole
                && !attacks.Any(attack => attack.Target != sole)) return [];

            // Match live creatures to the combat record in one battlefield pass, in a fixed order.
            var indices = new Dictionary<ObjectRef, int>(attacks.Count);
            var index = 0;
            foreach (var attack in attacks) indices.Add(attack.Attacker, index++);

            var found = new List<Candidate>(attacks.Count);
            foreach (var player in combat.Game.Players)
                foreach (var card in player.Zones.Battlefield.CardsView)
                    if (card is Permanent { IsPresentOnBattlefield: true } creature
                        && indices.TryGetValue(creature.Ref, out index) && creature.IsEffectivelyCreature())
                        found.Add(new(creature, creature.Ref, index));
            return found;
        }

        internal async ValueTask OfferAsync(ResolutionContext ctx, Candidate attacker)
        {
            if (Question(attacker) is not { } request || ctx.DecisionsOf(chooser) is not { } decisions) return;
            var question = DeclarativeChoice.Of(chooser, ctx.Game?.AsSeenBy(chooser), request);
            var chosen = await decisions.Ask(question with
            {
                Context = ctx.ForObject(question.Context),
                RebuildAfterDeparture = original =>
                {
                    _choices = null;
                    return Question(attacker) is { } left ? (DeclarativeChoice)original with { Request = left } : null;
                },
            }, ctx.Ct).ConfigureAwait(false);

            if (chosen is not [var to] || Question(attacker)?.Candidates?.Contains(to) != true
                || AttackTarget.From(to) is not { } target) return;
            var before = combat.Game.Services.Effects.Generation;
            if (!combat.Reselect(attacker.Card, target, attacker.AttackIndex)) return;

            // The pool is who is in the game, their planeswalkers and battles: none of it depends on what a creature
            // attacks. Nothing resolves or is checked between two choices (CR 608.2, 704.4), and a departure rebuilds it.
            // Any other change moves the generation further.
            if (combat.Game.Services.Effects.Generation == before + 1) _generation = before + 1;
            combat.Game.Services.EventBus.Publish(new AttackTargetChangedEvent(attacker.Card, to));
        }

        private ChoiceRequest? Question(Candidate attacker)
        {
            var creature = attacker.Card;
            if (chooser.HasLost || !ReferenceEquals(CombatStatus.Of(chooser), combat)
                || creature.Ref != attacker.Reference || !creature.IsEffectivelyCreature()
                || combat.AttackOf(creature, attacker.AttackIndex) is not { } attack) return null;
            var choices = Defenders;
            if (choices.Count == 0) return null;
            var current = attack.Target.Permanent is { } defending
                ? choices.OfType<Permanent>().FirstOrDefault(card =>
                    card.Ref == defending && AttackTarget.From(card) == attack.Target) ?? combat.Resolve(attack.Target)
                : combat.Resolve(attack.Target);
            if (choices is [var only] && ReferenceEquals(only, current)) return null;
            var name = creature.IsFaceDown ? "the face-down creature" : creature.Name;
            return new ChoiceRequest(ChoiceKind.PickOne, $"Choose what {name} is attacking",
                Min: 0, Max: 1, Candidates: choices) { Reselects = new AttackReselectionHint(creature, current) };
        }
    }
}
