using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot activates an ability whose whole effect is a power, toughness or keyword change until end of turn
/// (<see cref="TurnChangeRows"/>), shared by every bot.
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
        var shrinks = change is { Power: <= 0, Toughness: < 0, Keywords.Length: 0 };
        var givenUp = frame.Costs.Sum(cost => cost.PointsGivenUp(source));
        if (!shrinks && givenUp > 0) return false;

        var effects = game.Self.Game?.Services.Effects;
        var affected = change.Who.Foreseen(activation, game);

        if (Weakens(change))
            return game.CurrentPhase == StepStateType.DeclareBlockers && affected.Any(p => FightsYou(p, game.Self));

        if (shrinks)
        {
            var killed = affected.Where(p => p.IsEffectivelyCreature() && Dies(p, change.Toughness)).ToList();
            var theirs = killed.Where(p => p.Controller != game.Self).Select(SacrificeTradePolicy.Value).ToList();
            var gain = change.Who is Affected.Target ? theirs.DefaultIfEmpty(0).Max()
                : theirs.Sum() - killed.Where(p => p.Controller == game.Self).Sum(SacrificeTradePolicy.Value);
            return gain > givenUp;
        }

        var tapsSource = activation.Costs.Any(cost => cost is AdditionalCost { CostType: AdditionalCostType.Tap });
        return affected.Any(p => p.Controller == game.Self && p.IsEffectivelyCreature()
            && !Dies(p, change.Toughness) && Helps(p, change, frame, game, effects, tapped: tapsSource && p == source));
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

    private static bool Helps(Permanent creature, TurnChange change, ActivatedAbilityDef frame, GameContext game,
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
            // A sorcery-speed activation has no later moment.
            && (frame.Timing.SorcerySpeed || gained.Contains("Vigilance"));
    }
}
