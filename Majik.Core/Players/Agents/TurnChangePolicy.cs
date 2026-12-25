using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot activates an ability, or casts a spell, whose whole effect is a power, toughness or keyword change until
/// end of turn (<see cref="TurnChangeRows"/>), shared by every bot.
/// <list type="bullet">
///   <item>A change that shrinks is used to kill: the creatures of opponents it kills must be worth more than
///   what the costs give up and the bot's own creatures it kills.</item>
///   <item>A change that only takes power ("-2/-0") is used once blocks are declared, on a creature that would deal
///   its combat damage to the bot or its creatures.</item>
///   <item>Any other change is gone at cleanup, so no permanent, card or life is paid for it.</item>
///   <item>One that costs only mana or a tap waits until it matters in combat: evasion for a creature that can
///   attack, haste for one that arrived this turn, everything else once blocks are declared (CR 509.1h).</item>
/// </list>
/// A cost that taps other permanents is judged by <see cref="TapCostPolicy"/>, and one that sacrifices a chosen
/// permanent by <see cref="CreatureSacrificeActivationPolicy"/>: that one does pay for a change that wins, or with
/// what is leaving anyway.
/// A spell is judged by the same rules (<see cref="HoldsSpell"/>). One that gives hexproof, shroud, indestructible or
/// protection is also cast in answer to an opponent's spell or ability that would hurt the permanents it covers, or to save
/// a creature in combat, and held otherwise.
/// </summary>
public static class TurnChangePolicy
{
    private static readonly string[] Evasion = ["Flying", "Fear", "Intimidate", "Menace"];

    /// <summary>Whether this policy judges <paramref name="ability"/>.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent }
        && !TapCostPolicy.HasCountedTap(ability) && !ability.Costs.OfType<ISacrificeChoiceCost>().Any()
        && TurnChangeRows.Of(frame.Effect) is not null;

    /// <summary>False when <paramref name="ability"/> is judged here and is not worth activating now.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!Judges(ability)) return true;
        var activation = (ActivatedAbility)ability;
        var frame = (ActivatedAbilityDef)activation.Definition!;
        var source = (Permanent)activation.Source;
        var change = TurnChangeRows.Of(frame.Effect)!;
        var shrinks = Shrinks(change);
        var givenUp = frame.Costs.Sum(cost => cost.PointsGivenUp(source));
        if (!shrinks && givenUp > 0) return false;

        var effects = game.Self.Game?.Services.Effects;
        var affected = change.Who.Foreseen(activation, game);

        if (Weakens(change))
            return game.CurrentPhase == StepStateType.DeclareBlockers && affected.Any(p => FightsYou(p, game.Self));

        if (shrinks) return KillGain(change, affected, game.Self) > givenUp;

        var tapsSource = activation.Costs.Any(cost => cost is AdditionalCost { CostType: AdditionalCostType.Tap });
        return affected.Any(p => p.Controller == game.Self && p.IsEffectivelyCreature()
            && !Dies(p, change.Toughness)
            && Helps(p, change, frame.Timing.SorcerySpeed, game, effects, tapped: tapsSource && p == source));
    }

    /// <summary>Whether <paramref name="self"/> holds the spell of <paramref name="definition"/>: its whole effect is a change
    /// of this list that would gain nothing now. False for any other spell.</summary>
    public static bool HoldsSpell(SpellDefinition? definition, ICard card, Player self, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(game);
        if (definition is not { Effect: { } effect } || definition.Modes.Count > 0
            || TurnChangeRows.Of(effect) is not { } change) return false;
        var affected = Reached(change.Who, definition, card, self, game).ToList();
        if (Shrinks(change)) return KillGain(change, affected, self) <= 0;
        if (Weakens(change))
            return !(game.CurrentPhase == StepStateType.DeclareBlockers && affected.Any(p => FightsYou(p, self)));
        // "+3/-3": another player's creature it kills.
        if (change.Toughness < 0 && affected.Any(p => p.Controller != self && p.IsEffectivelyCreature() && Dies(p, change.Toughness)))
            return false;

        var mine = affected.Where(p => p.Controller == self).ToList();
        var protective = change.Keywords.Where(IsProtective).ToList();
        if (protective.Count > 0)
        {
            if (mine.Any(p => ThreatenedOnTheStack(p, self, game, protective.Contains("Indestructible")) || Saves(p, change, self, game)))
                return false;
            if (change is { Power: 0, Toughness: 0 } && protective.Count == change.Keywords.Length) return true;
            change = change with { Keywords = [.. change.Keywords.Where(k => !IsProtective(k))] };
        }

        var effects = self.Game?.Services.Effects;
        var sorcery = CurrentTypes.HasType(card, CardType.Sorcery);
        return !mine.Any(p => p.IsEffectivelyCreature() && !Dies(p, change.Toughness)
            && Helps(p, change, sorcery, game, effects, tapped: false));
    }

    private static IEnumerable<Permanent> Reached(Affected who, SpellDefinition definition, ICard card, Player self,
        GameContext game)
    {
        if (who is Affected.Each each)
            return game.AllPlayers.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Where(permanent => each.Includes(permanent, self));
        if (who is Affected.Target target && target.Slot < definition.TargetRequests.Count)
            return TargetEvaluator.Candidates(definition.TargetRequests[target.Slot].Spec, game,
                new TargetChooser(self, card, SourceIsSpell: true)).OfType<Permanent>();
        return [];
    }

    private static bool Shrinks(TurnChange change) => change is { Power: <= 0, Toughness: < 0, Keywords.Length: 0 };

    // What the deaths it causes are worth: a target takes the best one, a group takes the bot's own too.
    private static double KillGain(TurnChange change, IEnumerable<Permanent> affected, Player self)
    {
        var killed = affected.Where(p => p.IsEffectivelyCreature() && Dies(p, change.Toughness)).ToList();
        var theirs = killed.Where(p => p.Controller != self).Select(p => (double)SacrificeTradePolicy.Value(p)).ToList();
        return change.Who is Affected.Target ? theirs.DefaultIfEmpty(0).Max()
            : theirs.Sum() - killed.Where(p => p.Controller == self).Sum(p => (double)SacrificeTradePolicy.Value(p));
    }

    private static bool IsProtective(string keyword) => keyword is "Hexproof" or "Shroud" or "Indestructible"
        || keyword.StartsWith("Protection from ", StringComparison.OrdinalIgnoreCase);

    // CR 608.2: what waits on the stack and aims at it, or for indestructible a spell of an opponent's that aims at nothing
    // and may destroy it. A spell whose data says it destroys and shrinks nothing is no threat.
    private static bool ThreatenedOnTheStack(Permanent permanent, Player self, GameContext game, bool indestructible)
    {
        foreach (var waiting in game.Stack.GetAll())
        {
            if (ReferenceEquals(waiting.Controller, self)) continue;
            var aimed = (waiting as Majik.Core.Spells.Spell)?.ChosenTargets;
            if (aimed is { Count: > 0 })
            {
                if (aimed.IndexOf(permanent) >= 0) return true;
                continue;
            }

            if (waiting is not Majik.Core.Spells.Spell spell) return true;
            if (indestructible && (game.SpellDefinitions?.Invoke(spell.Card, spell.Controller)?.Effect is not { } effect
                || effect.DescribeRecipientChange() is { Helps: false })) return true;
        }

        return false;
    }

    // CR 510.1, 704.5g, 704.5h: it fights creatures whose damage would destroy it, and the change keeps it.
    private static bool Saves(Permanent creature, TurnChange change, Player self, GameContext game)
    {
        if (game.CurrentPhase != StepStateType.DeclareBlockers || CombatStatus.Of(self) is not { CombatDamageDealt: false } combat
            || !creature.IsEffectivelyCreature() || CombatAbilities.HasIndestructible(creature)) return false;
        var fighters = combat.BlockersOf(creature).Concat(combat.AttackersBlockedBy(creature))
            .Where(other => other.Controller != self).ToList();
        var damage = fighters.Sum(other => Math.Max(0, other.GetEffectivePower()));
        var needed = creature.GetEffectiveToughness() - creature.MarkedDamage;
        if (damage <= 0 || damage < needed && !fighters.Any(other => CombatAbilities.HasKeyword(other, "Deathtouch"))) return false;
        return change.Keywords.Contains("Indestructible") || damage < needed + change.Toughness;
    }

    /// <summary>
    /// What a target is worth to <paramref name="self"/> for a change that gives power and takes toughness ("+3/-3"), which is
    /// neither a help nor a harm until the creature is known: another player's creature it kills is worth the creature, the
    /// bot's own one it kills costs as much, and one that lives through it is worth less than 1. Null for any other effect.
    /// </summary>
    public static double? WorthOfATrade(EffectDef? effect, object candidate, Player self)
    {
        if (effect is null || TurnChangeRows.Of(effect) is not { Who: Affected.Target, Power: > 0, Toughness: < 0 } change
            || candidate is not Permanent creature) return null;
        var own = ReferenceEquals(creature.Controller, self);
        if (!creature.IsEffectivelyCreature() || !Dies(creature, change.Toughness))
            return own ? Math.Clamp(creature.GetEffectivePower() / 100.0, 0, 0.9) : -1;
        var worth = 1 + SacrificeTradePolicy.Value(creature);
        return own ? -1 - worth : worth;
    }

    /// <summary>Whether <paramref name="effect"/> only takes power and <paramref name="candidate"/> is a creature that would
    /// use it on <paramref name="self"/> in this combat: the target such a change is for.</summary>
    public static bool WeakensAnEnemyInCombat(EffectDef? effect, object candidate, Player self) =>
        effect is not null && TurnChangeRows.Of(effect) is { } change && Weakens(change)
        && candidate is Permanent creature && FightsYou(creature, self);

    private static bool Weakens(TurnChange change) => change is { Power: < 0, Toughness: 0, Keywords.Length: 0 };

    // CR 510.1: it attacks the player, or fights a creature of theirs, and has damage left to deal.
    private static bool FightsYou(Permanent creature, Player self) =>
        creature.Controller != self && creature.GetEffectivePower() > 0
        && CombatStatus.Of(self) is { CombatDamageDealt: false } combat
        && (combat.IsUnblocked(creature) && combat.DefendingPlayerOf(creature) == self
            || combat.BlockersOf(creature).Concat(combat.AttackersBlockedBy(creature)).Any(other => other.Controller == self));

    private static bool Dies(Permanent creature, int toughness) =>
        toughness < 0 && (creature.GetEffectiveToughness() + toughness <= 0
            || !CombatAbilities.HasIndestructible(creature) && creature.GetEffectiveToughness() + toughness <= creature.MarkedDamage);

    private static bool Helps(Permanent creature, TurnChange change, bool sorcerySpeed, GameContext game,
        ContinuousEffectsService? effects, bool tapped)
    {
        var gained = change.Keywords.Where(k => !CombatAbilities.HasKeyword(creature, k)).ToList();
        if (game.CurrentPhase == StepStateType.DeclareBlockers)
            return game.Combat?.IsAttackingOrBlocking(creature) == true
                && (change.Power != 0 || change.Toughness != 0 || gained.Any(k => !Evasion.Contains(k) && k is not ("Haste" or "Vigilance" or "Reach")));
        if (game.Self != game.ActivePlayer) return false;
        if (game.CurrentPhase == StepStateType.DeclareAttackers)
            return game.Combat?.IsAttacking(creature) == true && gained.Any(Evasion.Contains);
        if (tapped || game.CurrentPhase is not (StepStateType.PreCombatMain or StepStateType.BeginningOfCombat)) return false;
        if (gained.Contains("Haste") && creature.HasSummoningSickness && !creature.IsTapped && creature.GetEffectivePower() + change.Power > 0) return true;
        return CombatDeclarationRules.AttackerReason(creature, game.Self, effects) is null
            // A sorcery-speed one has no later moment.
            && (sorcerySpeed || gained.Contains("Vigilance"));
    }
}
