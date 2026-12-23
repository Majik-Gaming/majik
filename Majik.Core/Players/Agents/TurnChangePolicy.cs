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
///   <item>Any other change is gone at cleanup, so no permanent, card or life is paid for it.</item>
///   <item>One that costs only mana or a tap waits until it matters in combat: evasion for a creature that can
///   attack, haste for one that arrived this turn, everything else once blocks are declared (CR 509.1h).</item>
/// </list>
/// A cost that taps other permanents is judged by <see cref="TapCostPolicy"/>.
/// </summary>
public static class TurnChangePolicy
{
    private static readonly string[] Evasion = ["Flying", "Fear", "Intimidate", "Menace"];

    /// <summary>Whether this policy judges <paramref name="ability"/>.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent }
        && !TapCostPolicy.HasCountedTap(ability) && TurnChangeRows.Of(frame.Effect) is not null;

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
        var givenUp = GivenUp(activation, frame, source, game.Self);
        if (!shrinks && givenUp > 0) return false;

        var effects = game.Self.Game?.Services.Effects;
        var affected = change.Who switch
        {
            Affected.ThisObject => [source],
            Affected.Each each when effects is not null => game.AllPlayers
                .SelectMany(p => p.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Where(p => LiveDefinition.Picks(each.Filter, new LiveScope(source, game.Self, effects), p)),
            Affected.Target => ActivationTargetPreview.Single(activation, game, effects)?.LegalCandidates.OfType<Permanent>() ?? [],
            _ => [],
        };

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

    /// <summary>What the costs take from <paramref name="self"/> for good, in <see cref="SacrificeTradePolicy.Value"/> points.</summary>
    private static int GivenUp(ActivatedAbility activation, ActivatedAbilityDef frame, Permanent source, Player self)
    {
        var total = 0;
        foreach (var cost in frame.Costs)
            total += cost switch
            {
                CostDef.SacrificeSelf => SacrificeTradePolicy.GiveUpValue(source),
                CostDef.Discard discard => CreatureSacrificeActivationPolicy.PointsPerCard * discard.Count,
                CostDef.Life or CostDef.RemoveCounters => 1,
                _ => 0,
            };
        foreach (var cost in activation.Costs.OfType<ISacrificeChoiceCost>())
            total += SacrificeTradePolicy.LeastValuableFirst(cost.EligiblePermanents(self), source)
                .Take(cost.SacrificeCount)
                .Sum(p => CreatureSacrificeActivationPolicy.ReturnsWhenItDies(p) ? 0 : Math.Max(1, SacrificeTradePolicy.GiveUpValue(p)));
        return total;
    }
}
