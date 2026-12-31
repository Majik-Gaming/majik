using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Kind = Majik.Core.Definitions.TriggerDef.BlockEventKind;

namespace Majik.Core.Players.Agents;

internal static partial class BlockKeywordForecast
{
    internal readonly record struct Size(int Power, int Toughness, int Marked = 0, int Counters = 0, bool Deathtouch = false,
        bool FirstStrike = false, bool Trample = false)
    {
        internal int DamageOf(Permanent creature) =>
            (creature.ActiveEffects?.AssignsByToughness(creature) == true ? Toughness : Power) - Counters;

        internal int CombatDamage(Permanent creature)
        {
            var byToughness = creature.ActiveEffects?.AssignsByToughness(creature) == true;
            return Math.Max(0, (byToughness ? creature.GetEffectiveToughness() + Toughness
                : creature.GetEffectivePower() + Power) - Counters);
        }

        internal int Left(Permanent creature, int toughness)
        {
            var current = toughness + Toughness - Counters;
            if (current <= 0 || Marked == 0 && !Deathtouch || CombatAbilities.HasIndestructible(creature)) return current;
            return Deathtouch ? 0 : current - Marked;
        }

        internal bool CanFight(Permanent creature, int toughness) =>
            Left(creature, toughness) is > 0 and var left
            && (left > creature.MarkedDamage || CombatAbilities.HasIndestructible(creature));

        public static Size operator +(Size left, Size right) =>
            new(left.Power + right.Power, left.Toughness + right.Toughness, left.Marked + right.Marked,
                left.Counters + right.Counters, left.Deathtouch || right.Deathtouch,
                left.FirstStrike || right.FirstStrike, left.Trample || right.Trample);
    }

    internal readonly record struct Duel(Size Attacker, Size Blocker, Permanent Source, Permanent Guard)
    {
        // Apply the block's size changes before forecasting the assigned packet (CR 509.3, 510.1, 615).
        internal int AttackDamage(Permanent attacker, int? damage = null, int? toughness = null, int? guardToughness = null) =>
            StandingDamageForecast.Combat(attacker, Guard, Guard, AttackAssigned(attacker, damage, toughness, guardToughness),
                includeSpendable: WatchesDamage);

        internal int BlockDamage(Permanent blocker, int? toughness = null, int? damage = null, int? guardToughness = null) =>
            StandingDamageForecast.Combat(Source, blocker, Source, BlockAssigned(blocker, toughness, damage, guardToughness),
                includeSpendable: WatchesDamage);

        private bool WatchesDamage => Source.Controller?.Game?.Services.Triggers.HasWatchedDamage == true;

        /// <summary>What the attacker assigns, for a caller that reads every damage replacement itself (CR 510.1, 616).</summary>
        internal int AttackAssigned(Permanent attacker, int? damage = null, int? toughness = null, int? guardToughness = null) =>
            !Attacker.CanFight(attacker, toughness ?? attacker.GetEffectiveToughness())
            || !Blocker.CanFight(Guard, guardToughness ?? Guard.GetEffectiveToughness()) ? 0
            : damage is { } projected ? Math.Max(0, projected + Attacker.DamageOf(attacker)) : Attacker.CombatDamage(attacker);

        internal int BlockAssigned(Permanent blocker, int? toughness = null, int? damage = null, int? guardToughness = null) =>
            !Blocker.CanFight(blocker, guardToughness ?? blocker.GetEffectiveToughness())
            || !Attacker.CanFight(Source, toughness ?? Source.GetEffectiveToughness()) ? 0
            : damage is { } projected ? Math.Max(0, projected + Blocker.DamageOf(blocker)) : Blocker.CombatDamage(blocker);

        internal int BlockToughness(Permanent blocker, int? toughness = null) =>
            Blocker.Left(blocker, toughness ?? blocker.GetEffectiveToughness());
        internal int AttackToughness(Permanent attacker, int? toughness = null) =>
            Attacker.Left(attacker, toughness ?? attacker.GetEffectiveToughness());
    }

    internal static bool HasPrintedChanges(Permanent creature) =>
        creature.Controller?.Game?.Services.Triggers is { HasBlockChangeListeners: true, HasBlockSizeListeners: true };

    internal static (EffectDef.ModifyPt Pump, QuantityDef.Scaled? Count)? SizeChange(TriggeredAbilityDef? frame)
    {
        if (frame is not { When: TriggerDef.BlockChange { Kind: not Kind.Unblocked }, Optional: false, If: null, Targets.Count: 0 }
            || frame.Effect.BlockSizeProjection() is not { } change)
            return null;
        return change.Pump.Duration == DurationDef.UntilEndOfTurn
            && change.Pump.Who is Affected.ThisObject or Affected.TriggeringPermanent
            ? change : null;
    }

    // CR 120.3e: damage that the combatant itself takes as it blocks or becomes blocked counts against its toughness.
    private static int DamageToSubject(TriggeredAbilityDef? frame) => frame is
    {
        When: TriggerDef.BlockChange { Kind: not Kind.Unblocked, PrintedReference: null }, Optional: false, If: null, Targets.Count: 0,
        Effect: EffectDef.DealDamage { Recipient: Affected.TriggeringPermanent, Amount: QuantityDef.Fixed { Value: > 0 and var amount } },
    } ? amount : 0;

    internal static bool ChangesSize(TriggeredAbilityDef? frame) => SizeChange(frame) is not null || DamageToSubject(frame) > 0;

    internal static Duel ForPair(Permanent attacker, Permanent blocker)
    {
        var changes = HasPrintedChanges(attacker) ? PrintedChanges([new(blocker, attacker)]) : null;
        var loss = FlankingLoss(attacker, blocker);
        return new(changes?.GetValueOrDefault(attacker) ?? default,
            (changes?.GetValueOrDefault(blocker) ?? default) + new Size(-loss, -loss), attacker, blocker);
    }

    internal static Dictionary<Permanent, Size>? ForPlan(IReadOnlyList<BlockerDeclaration> blocks,
        StandingDamageForecast.CombatPreview? preview = null, Action<Permanent, object, int>? recordOtherHit = null)
    {
        if (blocks.Count == 0) return null;
        var changes = HasPrintedChanges(blocks[0].Attacker) ? PrintedChanges(blocks, preview, recordOtherHit) : null;
        for (var i = 0; i < blocks.Count; i++)
        {
            var (blocker, attacker) = blocks[i];
            var flanking = FlankingLoss(attacker, blocker);
            if (flanking > 0) Add(ref changes, blocker, new(-flanking, -flanking));
            if (!HasRampage(attacker) || i != FirstMatching(blocks, attacker, Kind.BecomesBlocked)) continue;
            var count = Count(blocks, attacker, Kind.BecomesBlocked);
            var rampage = RampageBonus(attacker, count);
            if (rampage != 0) Add(ref changes, attacker, new(rampage, rampage));
        }
        return changes;
    }

    internal static bool SurvivesSharedBlock(Permanent blocker, Permanent attacker, IReadOnlyList<BlockerDeclaration> blocks)
    {
        BlockerDeclaration[] proposal = [.. blocks, new(blocker, attacker)];
        var changes = ForPlan(proposal);
        var incoming = 0;
        foreach (var pair in proposal)
        {
            if (pair.Blocker != blocker) continue;
            var change = changes?.GetValueOrDefault(pair.Attacker) ?? default;
            if (change.CanFight(pair.Attacker, pair.Attacker.GetEffectiveToughness()))
                incoming += StandingDamageForecast.Combat(pair.Attacker, blocker, blocker, change.CombatDamage(pair.Attacker));
        }
        return (changes?.GetValueOrDefault(blocker) ?? default).Left(blocker, blocker.GetEffectiveToughness()) > incoming + blocker.MarkedDamage;
    }

    internal static bool GangKills(Permanent attacker, IReadOnlyList<Permanent> blockers)
    {
        var damage = 0;
        if (!HasPrintedChanges(attacker))
        {
            for (var i = 0; i < blockers.Count; i++) damage += BlockerDamage(blockers[i], attacker);
            return damage >= (long)attacker.GetEffectiveToughness() + RampageBonus(attacker, blockers.Count);
        }

        var pairs = new BlockerDeclaration[blockers.Count];
        for (var i = 0; i < blockers.Count; i++) pairs[i] = new(blockers[i], attacker);
        var changes = ForPlan(pairs);
        foreach (var blocker in blockers)
        {
            var change = changes?.GetValueOrDefault(blocker) ?? default;
            if (change.CanFight(blocker, blocker.GetEffectiveToughness()))
                damage += StandingDamageForecast.Combat(attacker, blocker, attacker, change.CombatDamage(blocker));
        }
        return damage >= (changes?.GetValueOrDefault(attacker) ?? default).Left(attacker, attacker.GetEffectiveToughness());
    }

    // CR 509.3a-d: a plan predicts declarations. A group event fires once for its subject,
    // while a pair event can fire once for each opposing creature.
    private static Dictionary<Permanent, Size>? PrintedChanges(IReadOnlyList<BlockerDeclaration> blocks,
        StandingDamageForecast.CombatPreview? preview = null, Action<Permanent, object, int>? recordOtherHit = null)
    {
        var triggers = blocks[0].Attacker.Controller!.Game!.Services.Triggers.CombatForecastTriggers;
        Dictionary<Permanent, Size>? changes = null;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            // Most abilities of this kind watch their own creature: one outside the plan is passed over first.
            if (trigger.Definition is not { When: TriggerDef.BlockChange when } frame || trigger.Source is not Permanent source
                || when.PrintedReference is not null && !TakesPart(blocks, source)) continue;
            var change = SizeChange(frame);
            var damage = change is null ? DamageToSubject(frame) : 0;
            if (change is null && damage == 0) continue;

            var (pump, amount) = change.GetValueOrDefault();
            var grant = frame.Effect is EffectDef.Sequence { Steps: [EffectDef.ModifyPt _, EffectDef.GrantKeywords keywords] }
                && keywords.Who == pump?.Who && keywords.Duration == DurationDef.UntilEndOfTurn ? keywords : null;
            var firstStrike = grant?.Keywords.Any(keyword => keyword.Name == "First strike") == true;
            var trample = grant?.Keywords.Any(keyword => keyword.Name == "Trample") == true;
            var owner = trigger.Controller;
            bool? works = null;
            if (when.Includes(Kind.Blocks)) Project(Kind.Blocks);
            // An attack that is only planned has yet to meet the first half of "attacks or blocks" (CR 508.3a).
            if (when.Includes(Kind.BecomesBlocked) || when.Kind == Kind.AttacksOrBlocks) Project(Kind.BecomesBlocked);

            void Project(Kind direction)
            {
                for (var j = 0; j < blocks.Count; j++)
                {
                    var (subject, other) = Combatants(blocks[j], direction);
                    if (works == false || !when.IncludesSubject(subject, source, owner)
                        || direction == Kind.BecomesBlocked && when.Kind == Kind.AttacksOrBlocks
                            && CombatStatus.Of(subject)?.IsAttacking(subject) == true
                        || !when.Subject.MatchesFilter(subject, source, owner, atDeclaration: true)
                        || !when.MatchesOpposite(other, source, owner)
                        || !when.PerPair && j != FirstMatching(blocks, subject, direction, when, source, owner)
                        || !(works ??= source.IsPresentOnBattlefield && trigger.IsActiveFace() && source.EffectiveAbilities.Contains(trigger)))
                        continue;
                    var named = when.PrintedReference is not null && when.PerPair ? other : subject;
                    if (damage > 0)
                    {
                        var hit = preview?.Invoke(source, named, damage, null, null)
                            ?? BlockChangeValue.DamageHit(owner, named, source, damage);
                        if (hit is { Target: Permanent recipient, Amount: > 0 } && recipient.IsEffectivelyCreature())
                            Add(ref changes, recipient, DamageMark(source, hit.Amount));
                        else if (hit is { Target: { } otherTarget, Amount: > 0 })
                            recordOtherHit?.Invoke(source, otherTarget, hit.Amount);
                        continue;
                    }
                    if (pump is null) continue;
                    var affected = pump.Who is Affected.ThisObject ? source : named;
                    var x = 0;
                    if (amount is { Inner: QuantityDef.CreaturesBlockingIt count })
                    {
                        var counted = count.FromEvent ? named : source;
                        var combatants = Count(blocks, counted, count.OtherAttackers ? Kind.Blocks : Kind.BecomesBlocked);
                        x = count.AmountFor(combatants) * amount.Multiplier;
                    }
                    var power = pump.Power.Printed ?? x * pump.Power.XMultiplier.GetValueOrDefault();
                    var toughness = pump.Toughness.Printed ?? x * pump.Toughness.XMultiplier.GetValueOrDefault();
                    if (power != 0 || toughness != 0 || firstStrike || trample)
                        Add(ref changes, affected, new(power, toughness, FirstStrike: firstStrike, Trample: trample));
                }
            }
        }
        return changes;
    }

    // A player-directed block trigger can also mark a creature before combat damage (CR 509.3, 614.9).
    internal static Dictionary<Permanent, Size>? ForPlanWithRedirection(Player defender,
        IReadOnlyList<Permanent> attackers, BlockPlan plan, StandingDamageForecast.CombatPreview? preview,
        out int lifeCost, Action<Permanent, object, int>? recordOtherHit = null)
    {
        Dictionary<Permanent, Size>? moved = null;
        var price = BlockChangeValue.LifeCostOf(defender, plan.Blockers, attackers, preview, RecordMoved);
        var fromCreature = 0;
        var changes = ForPlan(plan.Blockers, preview, RecordOther);
        if (moved is not null)
            foreach (var (recipient, change) in moved)
                Add(ref changes, recipient, change);
        lifeCost = price + fromCreature;
        return changes;

        void RecordMoved(Permanent source, object recipient, int amount)
        {
            if (recipient is Permanent creature && creature.IsEffectivelyCreature())
                Add(ref moved, creature, DamageMark(source, amount));
            else recordOtherHit?.Invoke(source, recipient, amount);
        }

        void RecordOther(Permanent source, object recipient, int amount)
        {
            if (recipient == defender) fromCreature += amount;
            recordOtherHit?.Invoke(source, recipient, amount);
        }
    }

    private static Size DamageMark(Permanent source, int amount)
    {
        var counters = CombatAbilities.HasInfect(source) || CombatAbilities.HasKeyword(source, "Wither");
        return new(0, 0, counters ? 0 : amount, counters ? amount : 0, CombatAbilities.HasDeathtouch(source));
    }

    private static bool TakesPart(IReadOnlyList<BlockerDeclaration> blocks, Permanent creature)
    {
        for (var i = 0; i < blocks.Count; i++)
            if (blocks[i].Blocker == creature || blocks[i].Attacker == creature) return true;
        return false;
    }

    private static int FirstMatching(IReadOnlyList<BlockerDeclaration> blocks, Permanent who, Kind direction,
        TriggerDef.BlockChange? when = null, Permanent? source = null, Players.Player? owner = null)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            var (subject, other) = Combatants(blocks[i], direction);
            if (subject == who && (when is null || when.MatchesOpposite(other, source, owner!))) return i;
        }
        return -1;
    }

    private static int Count(IReadOnlyList<BlockerDeclaration> blocks, Permanent who, Kind direction)
    {
        var count = 0;
        for (var i = 0; i < blocks.Count; i++)
            if (Combatants(blocks[i], direction).Subject == who) count++;
        return count;
    }

    private static (Permanent Subject, Permanent Other) Combatants(BlockerDeclaration pair, Kind direction) =>
        direction == Kind.Blocks ? (pair.Blocker, pair.Attacker) : (pair.Attacker, pair.Blocker);

    private static void Add(ref Dictionary<Permanent, Size>? changes, Permanent target, Size delta)
    {
        changes ??= [];
        changes[target] = changes.GetValueOrDefault(target) + delta;
    }
}
