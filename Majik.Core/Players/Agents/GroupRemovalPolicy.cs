using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot activates an ability whose whole effect destroys, exiles or returns to hand a group (CR 701.8, 701.13, 400.3), shared by every bot:
/// only when what opponents would lose is worth more than what the bot would, its own source among it (in the group, or
/// sacrificed for the cost), plus what the other costs take for good. A destroyed group spares what is indestructible
/// (CR 702.12b). It reads the battlefield only, a face-down permanent as the 2/2 everyone sees (CR 708.2a). A cost that
/// sacrifices a chosen permanent is judged by <see cref="CreatureSacrificeActivationPolicy"/>.
/// </summary>
public static class GroupRemovalPolicy
{
    /// <summary>Whether this policy judges <paramref name="ability"/>.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent }
        && GroupOf(frame.Effect) is not null && !ability.Costs.OfType<ISacrificeChoiceCost>().Any()
        || IsCyclingSweep(ability);

    /// <summary>CR 702.29c: the discard pays for a separate group-removal trigger.</summary>
    public static bool IsCyclingSweep(IActivatedAbility ability) => CycleSweep(ability) is not null;

    private static EffectDef.Destroy? CycleSweep(IActivatedAbility ability) =>
        TriggerDef.SelfCycles.RequiredBy(ability)?.Effect is EffectDef.Destroy { Who: Affected.Each } sweep
            && GroupOf(sweep) is not null ? sweep : null;

    /// <summary>Compare an untargeted sweep and its conditional follow-up on the public board (CR 608.2c).</summary>
    public static bool HoldsConditionalSpell(GameContext game, ICard card, SpellDefinition spell)
    {
        if (spell.Effect is not EffectDef.Instructions
            { Steps: [var first, EffectDef.Conditional { Condition: ConditionDef.YouControl condition, Then: var second }] }
            || GroupOf(first) is null || GroupOf(second) is null) return false;

        var self = game.Self;
        var loss = LossFrom(first, source: null, self, game.AllPlayers);
        var context = new EffectContext(new ResolutionContext(self, null, game, []), card);
        // A forecast can still choose to pay with the permanent that meets the condition.
        // Count a possible loss on our side, and require the first instruction to do something useful.
        if (condition.Holds(context))
            loss += Math.Max(0, LossFrom(second, source: null, self, game.AllPlayers));
        return loss >= 0;
    }

    /// <summary>CR 701.21a. Wait until opponents would sacrifice more than the bot's side.</summary>
    internal static bool HoldsGroupSacrifice(GameContext game, ICard card, SpellDefinition spell) =>
        spell.Effect is EffectDef.EachPlayerSacrificesAll all && !Favourable(all.Victims(game, card), game);

    /// <summary>False when <paramref name="ability"/> is judged here and is not worth activating now.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (ability is not ActivatedAbility activation) return true;
        if (CycleSweep(activation) is { Who: Affected.Each sweep })
            return (activation.Definition is CyclingDef { Quality.Count: > 0 } || game.Self.Zones.Library.Count > 0)
                && Favourable(sweep.Foreseen(activation, game).Where(static p => !CombatAbilities.HasIndestructible(p)), game);
        if (!Judges(activation)) return true;
        var frame = (ActivatedAbilityDef)activation.Definition!;
        var source = (Permanent)activation.Source;
        var group = GroupOf(frame.Effect)!;
        var destroys = frame.Effect is EffectDef.Destroy;

        var leaving = group.Foreseen(activation, game)
            .Where(p => !destroys || !ShieldCounter.SurvivesDestroy(p))
            .ToHashSet();
        if (frame.Costs.Any(cost => cost is CostDef.SacrificeSelf or CostDef.ExileSelf)) leaving.Add(source);

        // The source is counted once, among what leaves, however it goes.
        var paid = frame.Costs.Where(cost => cost is not (CostDef.SacrificeSelf or CostDef.ExileSelf)).Sum(cost => cost.PointsGivenUp(source));
        return Favourable(leaving, game, paid);
    }

    /// <summary>The sweep a permanent makes without being asked, as it enters or in a step of its controller's or of every turn
    /// (CR 603.6a, 603.2b), or null. Of a sweep that a kicker replaces, the half that <paramref name="kicked"/> announces
    /// (CR 702.33e): a permanent that enters without being cast was not kicked (CR 400.7).</summary>
    internal static TriggeredAbilityDef? SweepAfterEntry(IAbility ability, bool kicked = false)
    {
        if (ability is not TriggeredAbility { Definition: { Optional: false, When: TriggerDef.EntersSelf or TriggerDef.YourStep or TriggerDef.EachPlayerStep } frame })
            return null;
        if (frame.Effect is EffectDef.InsteadIf { If: ConditionDef.SourceWasKicked } choice)
            frame = frame with { Effect = kicked ? choice.Instead : choice.Usually };
        return GroupOf(frame.Effect) is not null ? frame : null;
    }

    /// <summary>CR 603.6a, 608.2h. Compare the public permanents the entrant would remove with the same valuation used
    /// for other group removal. An even trade still puts a permanent into play, unless the entrant is in its own group.
    /// Linked exile counts in full: the group is away for as long as the entrant lives (CR 607.2a).</summary>
    internal static bool WorthEntering(TriggeredAbilityDef sweep, Permanent entrant, Player self, IReadOnlyList<Player> players)
    {
        var loss = LossFrom(sweep.Effect, entrant, self, players);
        // On the battlefield it is another object with another status than the one that enters (CR 110.5b, 400.7).
        if (!entrant.IsPresentOnBattlefield && GroupOf(sweep.Effect)!.IncludesItsSource(entrant, self)
            && !Survives(sweep.Effect, entrant))
            loss += SacrificeTradePolicy.GiveUpValue(entrant);
        return loss <= 0;
    }

    /// <summary>Whether the sweep waits for the end step (CR 513.1) and this turn's attack, with the bonus the entrant gives a
    /// group, first kills an opponent though each untapped creature there blocks one of the largest attackers.</summary>
    internal static bool AttackKillsBefore(TriggeredAbilityDef sweep, Permanent entrant, GameContext game)
    {
        var self = game.Self;
        if (sweep.When is not (TriggerDef.YourStep { Step: StepStateType.End } or TriggerDef.EachPlayerStep { Step: StepStateType.End })
            || !ReferenceEquals(game.ActivePlayer, self) || !game.CanPrepareForCombat) return false;
        var pumps = entrant.Definition?.Faces[0].Abilities.OfType<TriggeredAbilityDef>()
            .Where(frame => frame is { When: TriggerDef.EntersSelf, If: null }).Select(frame => frame.Effect)
            .OfType<EffectDef.ModifyPt>().ToArray() ?? [];
        var effects = self.Game?.Services.Effects;
        var attackers = self.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(creature => CombatDeclarationRules.AttackerReason(creature, self, effects) is null).ToArray();
        return game.Opponents.Any(foe => OpponentThreat.TakesTheLastLife(foe, attackers
            .Where(attacker => CombatDeclarationRules.DefendersFor(attacker, [foe], effects).Count > 0)
            .Select(attacker => OpponentThreat.AttackDamage(attacker) + Bonus(attacker)).OrderDescending()
            .Skip(foe.Zones.Battlefield.CardsView.OfType<Permanent>().Count(blocker =>
                blocker.IsPresentOnBattlefield && blocker.IsEffectivelyCreature() && !blocker.IsTapped)).Sum()));

        int Bonus(Permanent attacker) => pumps.Sum(pump => pump is { Who: Affected.Each group, Power: QuantityDef.Fixed power }
            && group.Includes(attacker, self) ? power.Value : 0);
    }

    /// <summary>What <paramref name="source"/>'s controller gains, less what they lose, from the groups it removes as it
    /// dies (CR 603.6c, 603.10a). It is not in the group: it is in the graveyard by then.</summary>
    internal static double DeathPoints(TriggeredAbilityDef frame, Permanent source, Player you) =>
        frame is { When: TriggerDef.DiesSelf, If: null, Optional: false } && GroupOf(frame.Effect) is not null
            && you.Game is { } game ? -LossFrom(frame.Effect, source, you, game.Players) : 0;

    /// <summary>Leaves at home each attacker whose own attack forces a losing draw or removes more of the bot's
    /// side than of the others' (CR 508.3a). Lethal combat damage can justify only the latter. A creature that must attack is put back by the declaration's judge
    /// (CR 508.1d).</summary>
    public static CombatPlan KeepHome(GameContext game, CombatPlan plan)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(plan);
        List<AttackerDeclaration>? kept = null;
        for (var i = 0; i < plan.Attackers.Count; i++)
        {
            var attack = plan.Attackers[i];
            if (AttackIsALoss(attack, game)) kept ??= [.. plan.Attackers.Take(i)];
            else kept?.Add(attack);
        }
        return kept is null ? plan : new CombatPlan(kept);
    }

    private static bool AttackIsALoss(AttackerDeclaration attack, GameContext game)
    {
        var abilities = attack.Attacker.EffectiveAbilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility { Definition:
                    { When: TriggerDef.AttacksSelf { While: null }, If: null, Optional: false } frame })
            {
                // CR 508.2, 704.5b. This draw resolves before even a lethal attack deals damage.
                if (PairedDrawPolicy.FixedDraws(frame.Effect) is > 0 and var draws && draws > game.Self.Zones.Library.Count
                    && CombatHitValue.DrawWorth(game.Self, game.Self, draws, optional: false) < 0) return true;
                if (GroupOf(frame.Effect) is not null
                    && LossFrom(frame.Effect, attack.Attacker, game.Self, game.AllPlayers) > 0
                    && !EndsTheGame(attack, game)) return true;
            }
        return false;
    }

    private static bool EndsTheGame(AttackerDeclaration attack, GameContext game) =>
        attack.DefendingPlayerOrPlaneswalker is Player defender
        && OpponentThreat.HarmOf(attack.Attacker, attack.Attacker.CombatDamagePower()).Kills(defender)
        && game.AllPlayers.All(player => player.HasLost || player == game.Self || player == defender);

    /// <summary>What the bot's side gains, less what it loses, when <paramref name="removal"/> takes its group now.</summary>
    internal static double PointsFrom(EffectDef removal, Permanent? source, GameContext game) =>
        -LossFrom(removal, source, game.Self, game.AllPlayers);

    // The source is left out: it is asked for separately where it can be in its own group.
    private static double LossFrom(EffectDef effect, Permanent? source, Player self, IReadOnlyList<Player> players)
    {
        var loss = 0.0;
        var group = GroupOf(effect)!;
        foreach (var player in players)
            foreach (var held in player.Zones.Battlefield.CardsView)
                if (held is Permanent { IsPresentOnBattlefield: true } permanent && !ReferenceEquals(source, permanent)
                    && group.Includes(permanent, self) && !Survives(effect, permanent))
                    loss += Loss(permanent, self);
        return loss;
    }

    // CR 122.1c, 701.19a, 702.12b: what survives a destruction is not lost.
    private static bool Survives(EffectDef effect, Permanent permanent) => effect is EffectDef.Destroy destroy
        && (ShieldCounter.SurvivesDestroy(permanent) || !destroy.CantBeRegenerated && permanent.HasRegenerationShield);

    private static bool Favourable(IEnumerable<Permanent> leaving, GameContext game, double paid = 0)
    {
        foreach (var permanent in leaving)
            paid += Loss(permanent, game.Self);
        return paid < 0;
    }

    // CR 102.3. Losing a teammate's permanent costs our side as well.
    private static int Loss(Permanent permanent, Player self) => permanent.Controller == self
        || permanent.Controller is { } controller && self.Game?.AreOpponents(self.Id, controller.Id) == false
        ? SacrificeTradePolicy.GiveUpValue(permanent)
        : -SacrificeTradePolicy.Value(permanent);

    // The record says which group it removes; a sequence that only holds a removal is not judged here, nor a group the
    // announced X sizes, which is not known before it is announced (EffectDef.DescribeXGroup).
    private static Affected.Each? GroupOf(EffectDef effect) =>
        effect is EffectDef.Destroy or EffectDef.Exile or EffectDef.ReturnToOwnersHand && effect.DescribeXGroup() is null ? effect.Removes : null;
}
