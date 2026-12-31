using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Kind = Majik.Core.Definitions.TriggerDef.BlockEventKind;

namespace Majik.Core.Players.Agents;

internal static partial class BlockKeywordForecast
{
    internal readonly record struct Size(int Power, int Toughness)
    {
        internal int DamageOf(Permanent creature) =>
            creature.ActiveEffects?.AssignsByToughness(creature) == true ? Toughness : Power;

        internal int CombatDamage(Permanent creature)
        {
            var byToughness = creature.ActiveEffects?.AssignsByToughness(creature) == true;
            return byToughness ? Math.Max(0, creature.GetEffectiveToughness() + Toughness)
                : Math.Max(0, creature.GetEffectivePower() + Power);
        }

        public static Size operator +(Size left, Size right) =>
            new(left.Power + right.Power, left.Toughness + right.Toughness);
    }

    internal readonly record struct Duel(Size Attacker, Size Blocker)
    {
        internal int AttackDamage(Permanent attacker, int? damage = null) =>
            damage is { } projected ? Math.Max(0, projected + Attacker.DamageOf(attacker)) : Attacker.CombatDamage(attacker);

        internal int BlockDamage(Permanent blocker) => BlockToughness(blocker) <= 0 ? 0
            : Blocker.CombatDamage(blocker);

        internal int BlockToughness(Permanent blocker) => blocker.GetEffectiveToughness() + Blocker.Toughness;
    }

    internal static bool HasPrintedChanges(Permanent creature) =>
        creature.Controller?.Game?.Services.Triggers is { HasBlockChangeListeners: true, HasBlockSizeListeners: true };

    internal static EffectDef.ModifyPt? SizeChange(TriggeredAbilityDef? frame)
    {
        if (frame is not { When: TriggerDef.BlockChange { Kind: not Kind.Unblocked }, Optional: false, If: null, Targets.Count: 0 })
            return null;
        var pump = frame.Effect switch
        {
            EffectDef.ModifyPt fixedPump => fixedPump,
            EffectDef.WhereX { Amount: QuantityDef.Scaled { Inner: QuantityDef.CreaturesBlockingIt }, Then: EffectDef.ModifyPt countedPump }
                => countedPump,
            _ => null,
        };
        return pump is not null && pump.Duration == DurationDef.UntilEndOfTurn
            && pump.Who is Affected.ThisObject or Affected.TriggeringPermanent
            ? pump : null;
    }

    internal static Duel ForPair(Permanent attacker, Permanent blocker)
    {
        var changes = HasPrintedChanges(attacker) ? PrintedChanges([new(blocker, attacker)]) : null;
        var loss = FlankingLoss(attacker, blocker);
        return new(changes?.GetValueOrDefault(attacker) ?? default,
            (changes?.GetValueOrDefault(blocker) ?? default) + new Size(-loss, -loss));
    }

    internal static Dictionary<Permanent, Size>? ForPlan(IReadOnlyList<BlockerDeclaration> blocks)
    {
        if (blocks.Count == 0) return null;
        var changes = HasPrintedChanges(blocks[0].Attacker) ? PrintedChanges(blocks) : null;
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
            if (pair.Attacker.GetEffectiveToughness() + change.Toughness > 0)
                incoming += change.CombatDamage(pair.Attacker);
        }
        return blocker.GetEffectiveToughness() + (changes?.GetValueOrDefault(blocker).Toughness ?? 0) > incoming;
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
            if (blocker.GetEffectiveToughness() + change.Toughness > 0)
                damage += change.CombatDamage(blocker);
        }
        return damage >= attacker.GetEffectiveToughness() + (changes?.GetValueOrDefault(attacker).Toughness ?? 0);
    }

    // CR 509.3a-d: a plan predicts declarations. A group event fires once for its subject,
    // while a pair event can fire once for each opposing creature.
    private static Dictionary<Permanent, Size>? PrintedChanges(IReadOnlyList<BlockerDeclaration> blocks)
    {
        var triggers = blocks[0].Attacker.Controller!.Game!.Services.Triggers.CombatForecastTriggers;
        Dictionary<Permanent, Size>? changes = null;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            var frame = trigger.Definition;
            if (SizeChange(frame) is not { } pump || frame?.When is not TriggerDef.BlockChange when
                || trigger.Source is not Permanent { IsPresentOnBattlefield: true } source
                || !trigger.IsActiveFace() || !source.EffectiveAbilities.Contains(trigger)) continue;

            var amount = (frame.Effect as EffectDef.WhereX)?.Amount as QuantityDef.Scaled;
            var owner = trigger.Controller;
            var matches = new WatchedSubjectMatches();
            if (when.Includes(Kind.Blocks)) Project(Kind.Blocks);
            if (when.Includes(Kind.BecomesBlocked)) Project(Kind.BecomesBlocked);

            void Project(Kind direction)
            {
                for (var j = 0; j < blocks.Count; j++)
                {
                    var (subject, other) = Combatants(blocks[j], direction);
                    if (!when.IncludesSubject(subject, source, owner)
                        || !when.MatchesOpposite(other, source, owner)
                        || !matches.For(when.Subject, subject, source, owner, atDeclaration: true)) continue;
                    if (!when.PerPair && j != FirstMatching(blocks, subject, direction, when, source, owner)) continue;
                    var named = when.PrintedReference is not null && when.PerPair ? other : subject;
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
                    if (power != 0 || toughness != 0) Add(ref changes, affected, new(power, toughness));
                }
            }
        }
        return changes;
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
