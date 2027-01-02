using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Payments;
using Majik.Core.Simulation;
using Majik.Core.Stack;

namespace Majik.Core.Players.Agents;

/// <summary>Prices the object a temporary combat change or shield gives up at the next end step (CR 603.7, 608.2c).</summary>
internal static class EndStepActivationWorth
{
    internal static bool HasCombatActivation(Player player)
    {
        var board = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < board.Count; i++)
        {
            var abilities = board[i].Abilities;
            for (var j = 0; j < abilities.Count; j++)
                if (abilities[j] is IActivatedAbility ability && IsCombatActivation(ability)) return true;
        }
        return false;
    }

    internal static bool IsCombatActivation(IActivatedAbility ability) => ability is ActivatedAbility
    {
        Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions
        {
            Steps: [var first, EffectDef.DelayedObjectAction { Timing: TokenFateTiming.NextEndStep, Subjects: [var who] }],
        } },
    } && TurnChangeRows.Of(first) is { Amount: null, Quoted: null } change
        && (change.Who is Affected.ThisObject && who is Affected.ThisObject
            || change.Who is Affected.Target { Slot: 0 } && who is Affected.Target { Slot: 0 });

    internal static bool IsDelayedShield(IActivatedAbility ability) => ability is ActivatedAbility
    {
        Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions
        {
            Steps: [EffectDef.PreventDamage { Recipient: Affected.Target { Slot: 0 } }, EffectDef.DelayedObjectAction
                { Timing: TokenFateTiming.NextEndStep, Action: TokenFateAction.ReturnToHand, Subjects: [Affected.ThisObject] }],
        } },
    };

    internal static bool RepeatsShield(IActivatedAbility ability) =>
        ability is ActivatedAbility { OnceEachTurn: false } && IsDelayedShield(ability);

    internal static bool RepeatsCombatBoost(IActivatedAbility ability) => ability is ActivatedAbility
    {
        OnceEachTurn: false,
        Costs: [ManaCostCost { ReadsTargets: false }],
        Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions
        {
            Steps: [var first, EffectDef.DelayedObjectAction
                { Timing: TokenFateTiming.NextEndStep, Action: TokenFateAction.Sacrifice, Subjects: [Affected.ThisObject] }],
        } },
    } && TurnChangeRows.Of(first) is
        { Who: Affected.ThisObject, Amount: null, Quoted: null, Power: > 0, Toughness: >= 0, Keywords.Length: 0 };

    internal static (int Value, object? Aim)? Best(ActivatedAbility ability, GameContext game)
    {
        if (ability is not
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions
                {
                    Steps: [var first, EffectDef.DelayedObjectAction
                        { Timing: TokenFateTiming.NextEndStep, Subjects: [var departing] } last],
                } }, Source: Permanent source,
            }) return null;

        if (first is EffectDef.PreventDamage { Recipient: Affected.Target { Slot: 0 } } shield
            && last.Action == TokenFateAction.ReturnToHand && departing is Affected.ThisObject)
            return ShieldValue(ability, game, source, shield);

        if (TurnChangeRows.Of(first) is not { Amount: null, Quoted: null } change) return null;
        if (change.Who is Affected.ThisObject && departing is Affected.ThisObject)
            return (new CombatBoost(game, ability, change, last.Action).Best([source]).Value, null);
        if (change.Who is not Affected.Target { Slot: 0 } || departing is not Affected.Target { Slot: 0 }) return null;
        var boost = new CombatBoost(game, ability, change, last.Action);
        return boost.CanMatter && ActivationTargetPreview.Single(ability, game, game.Self.Game?.Services.Effects) is { } request
            ? boost.Best(request.LegalCandidates) : (0, null);
    }

    private static (int, object?) ShieldValue(ActivatedAbility ability, GameContext game, Permanent source,
        EffectDef.PreventDamage shield)
    {
        if (!DamageShieldWorth.DamageIsComing(game)) return (0, null);
        var price = ability.Costs.OfType<ManaCostCost>().Sum(cost => cost.CostFor(game.Self).CheapestTotal)
            + Loss(game, source, TokenFateAction.ReturnToHand, LeavingAlready(game, TokenFateAction.ReturnToHand));
        return Aim(ability, game, target => DamageShieldWorth.ForActivation(game, shield, target, ability) - price);
    }

    private static (int, object?) Aim(ActivatedAbility ability, GameContext game, Func<object, int> worth)
    {
        var best = (Value: 0, Aim: (object?)null);
        if (ActivationTargetPreview.Single(ability, game, game.Self.Game?.Services.Effects) is not { } request) return best;
        foreach (var target in request.LegalCandidates)
        {
            var value = worth(target);
            if (value > best.Value) best = (value, target);
        }
        return best;
    }

    internal static bool CanPayRepeatedMana(GameContext game, ActivatedAbility ability, int uses)
    {
        if (ability.Costs is not [ManaCostCost { ReadsTargets: false }]) return false;
        var total = ActivationTotal.Of(Activatable.Of(ability), ability.Costs, game.Self, []);
        return !total.Match.HasX && total.Match.PhyrexianPips.Count == 0
            && CanPayRepeatedMana(total, new ManaAvailability(PaymentContext.For(game.Self)), ability, uses);
    }

    private static bool CanPayRepeatedMana(TotalCost total, ManaAvailability mana, ActivatedAbility ability, int uses) =>
        total.Match.IsZero || mana.CanPayWithAnySource(total.Match.RepeatSymbols(uses), total.Spend, ability.Source)
            == ManaAffordability.Payable;

    /// <summary>
    /// What a change of one creature, paid with that creature at the next end step, does to the combat in progress. The whole
    /// combat is forecast once for each defending player. A candidate changes only its own fight (the creatures it blocks or
    /// that block it, CR 510.1), so each one costs a forecast of that fight; only a change that seems to decide a player's
    /// fate is played again with everybody.
    /// </summary>
    private sealed class CombatBoost(GameContext game, ActivatedAbility ability, TurnChange change, TokenFateAction action)
    {
        // A shield of the defending player can stop a change that looks decisive. So many are played before the bot gives up.
        private const int MostDecisivePlays = 8;

        private readonly Player _self = game.Self;
        private readonly CombatState? _combat = game.Combat;
        private readonly AttackChange _bonus = new(change.Power, change.Toughness, Trample: change.Keywords.Contains("Trample"));
        private readonly Dictionary<Player, Side> _sides = [];
        private HashSet<Permanent>? _leaving;

        private sealed record Side(Player Defender, IReadOnlyList<Permanent> Fighters, BlockPlan Blocks,
            CombatExchangeForecast.Outcome Before)
        {
            internal readonly OpponentThreat.Harm Harm = Before.HarmTo(Defender);
            internal readonly bool Ends = Before.Kills(Defender);
            internal readonly HashSet<Permanent> Attackers = [.. Fighters];
            internal readonly ILookup<Permanent, Permanent> BlockersOf = Blocks.Blockers.ToLookup(pair => pair.Attacker, pair => pair.Blocker);
            internal readonly ILookup<Permanent, Permanent> BlockedBy = Blocks.Blockers.ToLookup(pair => pair.Blocker, pair => pair.Attacker);
        }

        // One of these abilities at a time (CR 117.3c): what it changes decides whether another creature is worth giving up.
        internal bool CanMatter => _combat is { DamageStep: CombatState.DamageProgress.Starting }
            && !game.Stack.ObjectsTopFirst.Any(item => item is ActivatedAbility waiting && waiting.Controller == _self
                && IsCombatActivation(waiting));

        internal (int Value, object? Aim) Best(IReadOnlyList<object> candidates)
        {
            var best = (Value: 0, Aim: (object?)null);
            if (!CanMatter) return best;
            List<(Permanent Creature, Side Side, int Loss)>? decisive = null;
            foreach (var candidate in candidates)
            {
                if (candidate is not Permanent creature || creature.Controller != _self || !creature.IsEffectivelyCreature()
                    || SideOf(creature) is not { } side) continue;
                var (value, decides) = Judge(creature, side);
                if (decides) (decisive ??= []).Add((creature, side, Loss(creature)));
                if (value > best.Value) best = (value, creature);
            }
            if (decisive is null) return best;
            // Several of them can be enough. The one that is worth least is given up.
            foreach (var (creature, side, loss) in decisive.OrderBy(each => each.Loss).Take(MostDecisivePlays))
            {
                var fighters = side.Attackers.Contains(creature) || side.BlockedBy.Contains(creature) ? side.Fighters : [.. side.Fighters, creature];
                if (Play(side.Defender, fighters, side.Blocks, _bonus, creature).Kills(side.Defender) != (side.Defender == _self))
                    return (SacrificeGain.Win - loss, creature);
            }
            return best;
        }

        private (int Value, bool Decides) Judge(Permanent creature, Side side)
        {
            var own = side.Defender == _self;
            if (!own && side.Ends) return default;
            var (fighters, blocks) = FightOf(creature, side);
            var before = fighters.Length == 0 ? null : CombatExchangeForecast.Play(side.Defender, fighters, blocks);
            var after = Play(side.Defender, fighters.Length == 0 ? [creature] : fighters, blocks, _bonus, creature);
            var was = before?.HarmTo(side.Defender) ?? default;
            var becomes = after.HarmTo(side.Defender);
            var kills = after.Kills(side.Defender)
                || new OpponentThreat.Harm(side.Harm.Life - was.Life + becomes.Life, side.Harm.Poison - was.Poison + becomes.Poison)
                    .Kills(side.Defender);
            if (!_combat!.BlockersDeclared)
                return (0, kills && (side.Attackers.Contains(creature) || FliesOverEveryBlocker(creature, side.Defender)));
            if (own ? side.Ends && !kills : kills) return (0, true);
            if (!own && RepeatsCombatBoost(ability) && _combat.DefenderOf(creature) == side.Defender && !_combat.IsBlocked(creature)
                && RepeatedBoostWins(creature, side)) return (SacrificeGain.Win - Loss(creature), false);

            var improvement = Exchange(after) - Exchange(before!);
            var damage = own ? Damage(before!, _self) - Damage(after, _self) : Damage(after, side.Defender) - Damage(before!, side.Defender);
            if (improvement <= 0 && improvement + damage <= 0) return default;
            var loss = after.Departures.Contains(creature) ? 0 : Loss(creature);
            return (loss > 0 ? improvement - loss : improvement + damage, false);
        }

        private Side? SideOf(Permanent creature)
        {
            if (!_combat!.BlockersDeclared)
                return _combat.DefenderOf(creature) is Player attacked
                    ? _sides.TryGetValue(attacked, out var open) ? open : _sides[attacked] = Unblockable(attacked) : null;
            if (!_combat.IsAttackingOrBlocking(creature)) return null;
            var defender = _combat.DefendingPlayerOf(creature) ?? _self;
            if (_sides.TryGetValue(defender, out var known)) return known;
            var fighters = _combat.AttackingCreatures(defender);
            var members = fighters.ToHashSet();
            var blocks = new BlockPlan([.. _combat.LiveBlockPairs().Where(pair => members.Contains(pair.Attacker))]);
            return _sides[defender] = new(defender, fighters, blocks, CombatExchangeForecast.Play(defender, fighters, blocks));
        }

        // CR 509.1: before blocks, only an attacker that nobody there can block is sure to deal its damage.
        private Side Unblockable(Player attacked)
        {
            var blockers = BlockersFor(attacked);
            Permanent[] sure = [.. _combat!.AttackingCreatures(attacked).Where(attacker => _combat.DefenderOf(attacker) == attacked
                && !blockers.Any(blocker => BlockLegality.CanBlock(blocker, attacker, _self.Game?.Services.Effects)))];
            return new(attacked, sure, BlockPlan.None, CombatExchangeForecast.Play(attacked, sure, BlockPlan.None));
        }

        private bool FliesOverEveryBlocker(Permanent creature, Player attacked)
        {
            if (!change.Keywords.Contains("Flying") || CombatAbilities.HasFlying(creature)) return false;
            var layers = _self.Game?.Services.Effects;
            return !BlockersFor(attacked).Any(blocker => BlockLegality.CanBlock(blocker, creature, layers)
                && BlockLegality.CanBlock(blocker, creature, layers, attackerFlying: true,
                    blockerCanBlockFlying: CombatAbilities.CanBlockFlying(blocker)));
        }

        private static Permanent[] BlockersFor(Player attacked) =>
            [.. BattlefieldGroupGatherer.ControlledBy(attacked).OfType<Permanent>().Where(card => !card.IsTapped && card.IsEffectivelyCreature())];

        private static (Permanent[] Fighters, BlockPlan Blocks) FightOf(Permanent creature, Side side)
        {
            if (side.Blocks.Blockers.Count == 0) return (side.Attackers.Contains(creature) ? [creature] : [], BlockPlan.None);
            var fighters = side.BlockedBy[creature].Distinct().ToList();
            var pairs = new List<BlockerDeclaration>();
            if (fighters.Count == 0) fighters.Add(creature);
            for (var i = 0; i < fighters.Count; i++)
                foreach (var blocker in side.BlockersOf[fighters[i]])
                {
                    pairs.Add(new(blocker, fighters[i]));
                    foreach (var other in side.BlockedBy[blocker])
                        if (other != fighters[i] && !fighters.Contains(other)) fighters.Add(other);
                }
            return ([.. fighters], new(pairs));
        }

        private static CombatExchangeForecast.Outcome Play(Player defender, IReadOnlyList<Permanent> attackers, BlockPlan blocks,
            AttackChange bonus, Permanent creature) =>
            CombatExchangeForecast.Play(defender, attackers, blocks, attackChange: bonus, changedCreature: creature);

        // CR 602.2b, 603.7: each activation pays again, while all of the delayed sacrifices name the same object.
        private bool RepeatedBoostWins(Permanent creature, Side side)
        {
            var total = ActivationTotal.Of(Activatable.Of(ability), ability.Costs, _self, []);
            if (total.Match.HasX || total.Match.PhyrexianPips.Count != 0) return false;
            var mana = new ManaAvailability(PaymentContext.For(_self));
            var most = total.Match.IsZero
                ? (int)Math.Min(int.MaxValue, Math.Max(side.Defender.LifeTotal, 10L) - Math.Min(0, creature.CombatDamagePower()))
                : mana.Potential / total.Match.CheapestTotal;
            most = Math.Min(most, int.MaxValue / Math.Max(_bonus.Power, _bonus.Toughness));
            var least = 1;
            while (least < most)
            {
                var probe = least + (int)(((long)most - least + 1) / 2);
                if (CanPayRepeatedMana(total, mana, ability, probe)) least = probe;
                else most = probe - 1;
            }
            return least > 1 && Play(side.Defender, side.Fighters, side.Blocks,
                _bonus with { Power = _bonus.Power * least, Toughness = _bonus.Toughness * least }, creature).Kills(side.Defender);
        }

        private int Exchange(CombatExchangeForecast.Outcome exchange) => exchange.Departures.Sum(creature =>
            (creature.Controller == _self ? -1 : 1) * SacrificeTradePolicy.GiveUpValue(creature));

        private static int Damage(CombatExchangeForecast.Outcome exchange, Player player) =>
            exchange.Hits.Where(hit => hit.Recipient == player).Sum(hit => hit.Amount);

        private int Loss(Permanent creature) => EndStepActivationWorth.Loss(game, creature, action, _leaving ??= LeavingAlready(game, action));
    }

    private static int Loss(GameContext game, Permanent objectLeaving, TokenFateAction action, HashSet<Permanent> leaving) =>
        !leaving.Contains(objectLeaving) && DelayedCombatValue.WillLeave(objectLeaving, action, game.Self)
            && !SacrificeSituation.IsDoomed(objectLeaving)
            ? SacrificeTradePolicy.GiveUpValue(objectLeaving) : 0;

    // CR 603.7: what another ability takes at this end step is not lost again. A card that only returns to hand still is.
    private static HashSet<Permanent> LeavingAlready(GameContext game, TokenFateAction action)
    {
        var leaving = new HashSet<Permanent>();
        game.Self.Game?.Services.Triggers.AnyDelayed((leaving, action, game.ActivePlayer), static (waiting, now, _) =>
        {
            TokenFateAction? fate = waiting.Program switch
            {
                TriggerProgram.DelayedActionProgram { Timing: TokenFateTiming.NextEndStep } departure => departure.Action,
                TriggerProgram.NextEndStepSacrificeProgram sacrifice when !sacrifice.YourStep || waiting.Controller == now.ActivePlayer =>
                    TokenFateAction.Sacrifice,
                TriggerProgram.NextEndStepExileProgram exile when !exile.YourStep || waiting.Controller == now.ActivePlayer =>
                    TokenFateAction.Exile,
                _ => null,
            };
            if (fate is { } comes && (comes == now.action || comes is TokenFateAction.Destroy or TokenFateAction.Sacrifice or TokenFateAction.Exile))
                foreach (var permanent in waiting.About.StillThere.OfType<Permanent>())
                    if (DelayedCombatValue.WillLeave(permanent, comes, waiting.Controller)) now.leaving.Add(permanent);
            return false;
        });
        return leaving;
    }
}
