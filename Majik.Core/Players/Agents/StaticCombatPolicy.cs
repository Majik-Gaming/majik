using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Public combat characteristics after declaring attackers or blockers (CR 508.1, 509.1, 613.6).
/// The live declaration still decides which proposals are legal.</summary>
internal sealed class StaticCombatPolicy(LegacyCapture capture, Player active, bool readsBlocking)
{
    private readonly CharacteristicsView _before = capture.Compute();
    private bool ReadsBlocking => readsBlocking;

    internal static bool ReadsDeclaration(ContinuousEffect effect) => Reads(effect, blockingOnly: false);

    private static bool Reads(ContinuousEffect effect, bool blockingOnly) =>
        effect is StaticAbilityEffect and IDefinedEffect { Def.Affects: ViewSelector selector }
        && selector switch
        {
            SourceSelector source => Reads(source.Filter, blockingOnly),
            AttachedToSelector attachment => Reads(attachment.Filter, blockingOnly),
            ZoneSelector group => Reads(group.Filter, blockingOnly),
            _ => false,
        };

    private static bool Reads(ObjectFilter filter, bool blockingOnly) => filter switch
    {
        ObjectFilter.And(var a, var b) => Reads(a, blockingOnly) || Reads(b, blockingOnly),
        ObjectFilter.Or(var a, var b) => Reads(a, blockingOnly) || Reads(b, blockingOnly),
        ObjectFilter.Not(var a) => Reads(a, blockingOnly),
        ObjectFilter.SourceMatches(var a) => Reads(a, blockingOnly),
        ObjectFilter.Blocking or ObjectFilter.IsBlockedNow => true,
        ObjectFilter.IsTappedNow or ObjectFilter.IsAttackingNow or ObjectFilter.IsAttackingAlone
            or ObjectFilter.InYourTurn or ObjectFilter.InAnotherTurn => !blockingOnly,
        _ => false,
    };

    internal static StaticCombatPolicy? For(Player player, bool forecastAttack = false)
    {
        if (player.Game is not { Services.Effects.HasStaticCombatCharacteristics: true } game) return null;
        var effects = game.Services.Effects;
        return new(LegacyBoard.CaptureForCombat(game), forecastAttack ? player : effects.ActivePlayer ?? player,
            effects.RegisteredEffects.Any(effect => Reads(effect, blockingOnly: true)));
    }

    internal Projection After(IReadOnlyList<Permanent> attackers, BlockPlan? blocks = null)
    {
        var attacking = attackers.ToDictionary(p => p.Ref);
        var attacksAlone = attackers.Count == 1 && !capture.Board.Objects.Any(row => row.Attacking && !attacking.ContainsKey(row.Ref));
        var blocking = readsBlocking ? blocks?.Blockers.ToLookup(d => d.Blocker.Ref, d => d.Attacker.Ref) : null;
        var blocked = readsBlocking ? blocks?.Blockers.Select(d => d.Attacker.Ref).ToHashSet() : null;
        return new(this, attackers, _before, Compute(capture.Board.Objects.Select(ForDeclaration)));

        BoardObject ForDeclaration(BoardObject row)
        {
            var attacks = attacking.TryGetValue(row.Ref, out var attacker);
            var blocksNow = blocking?.Contains(row.Ref) == true;
            if (!attacks && !blocksNow) return row;
            // Attacking taps an untapped creature unless it already has vigilance before declaration (CR 508.1f).
            return row with
            {
                Attacking = row.Attacking || attacks,
                AttackingAlone = row.Attacking ? row.AttackingAlone : attacks && attacksAlone,
                Tapped = attacks && !row.Attacking ? !CombatAbilities.HasVigilance(attacker!) : row.Tapped,
                Blocking = row.Blocking || blocksNow,
                Blocked = row.Blocked || blocked?.Contains(row.Ref) == true,
                BlockedAttackers = blocksNow ? [.. blocking![row.Ref]] : row.BlockedAttackers,
            };
        }
    }

    private CharacteristicsView Compute(IEnumerable<BoardObject> objects) =>
        LayerEngine.Compute(new BoardState(objects, capture.Board.Players)
        {
            ActivePlayer = active.Ref,
            CreatureTypes = capture.Board.CreatureTypes,
            TeamsByPlayer = capture.Board.TeamsByPlayer,
            HiddenZoneCounts = capture.Board.HiddenZoneCounts,
        }, capture.Effects);

    internal sealed class Projection(StaticCombatPolicy policy, IReadOnlyList<Permanent> attackers,
        CharacteristicsView before, CharacteristicsView after)
    {
        internal Projection WithBlocks(BlockPlan plan) => policy.ReadsBlocking && plan.Blockers.Count != 0
            ? policy.After(attackers, plan) : this;

        // CR 510.4, 704.5g, 611.3b. An effect can end before the regular damage step.
        internal Projection Without(IReadOnlySet<Permanent> departed)
        {
            var refs = departed.Select(creature => creature.Ref).ToHashSet();
            return new(policy, attackers, before, policy.Compute(after.Board.Objects.Where(row => !refs.Contains(row.Ref))));
        }

        // Keep live results for characteristics the hypothetical board didn't change. Legacy effects may not be data.
        internal bool Has(Permanent permanent, string keyword)
        {
            if (after.TryGet(permanent.Ref, out var now) && before.TryGet(permanent.Ref, out var was)
                && now.HasKeyword(keyword) != was.HasKeyword(keyword))
                return now.HasKeyword(keyword);
            return permanent.HasEffectiveKeyword(keyword);
        }

        internal (int Power, int Toughness) SizeDelta(Permanent permanent) =>
            after.TryGet(permanent.Ref, out var now) && before.TryGet(permanent.Ref, out var was)
                ? ((now.Power ?? 0) - (was.Power ?? 0), (now.Toughness ?? 0) - (was.Toughness ?? 0))
                : default;

        internal int Damage(Permanent permanent)
        {
            var delta = SizeDelta(permanent);
            return permanent.ActiveEffects?.AssignsByToughness(permanent) == true
                ? Math.Max(0, permanent.GetEffectiveToughness() + delta.Toughness)
                : Math.Max(0, permanent.GetEffectivePower() + delta.Power);
        }

        internal bool DefenderWinsTrade(Permanent attacker, Permanent blocker, int attackDamage, int attackToughness)
        {
            var blocking = policy.ReadsBlocking ? WithBlocks(new BlockPlan([new(blocker, attacker)])) : this;
            var blockDamage = blocking.Damage(blocker);
            var blockToughness = blocker.GetEffectiveToughness() + blocking.SizeDelta(blocker).Toughness;
            var attackFirst = Has(attacker, "First strike") || Has(attacker, "Double strike");
            var blockFirst = Has(blocker, "First strike") || Has(blocker, "Double strike");
            var firstIn = blockFirst ? blockDamage : 0;
            var firstOut = attackFirst ? attackDamage : 0;
            var attackerDies = Kills(blocker, attacker, firstIn, attackToughness);
            var blockerDies = Kills(attacker, blocker, firstOut, blockToughness);
            if (attackerDies || blockerDies) return attackerDies && !blockerDies;
            var regularIn = !blockFirst || Has(blocker, "Double strike") ? blockDamage : 0;
            var regularOut = !attackFirst || Has(attacker, "Double strike") ? attackDamage : 0;
            return Kills(blocker, attacker, firstIn + regularIn, attackToughness)
                && !Kills(attacker, blocker, firstOut + regularOut, blockToughness);
        }

        private bool Kills(Permanent by, Permanent target, int damage, int toughness) =>
            toughness <= 0 || !Has(target, "Indestructible")
                && (damage + target.MarkedDamage >= toughness || damage > 0 && Has(by, "Deathtouch"));

        internal bool CanBlock(Permanent blocker, Permanent attacker, ContinuousEffectsService? effects) =>
            BlockLegality.CanBlock(blocker, attacker, effects, Has(attacker, "Flying"),
                Has(blocker, "Flying") || Has(blocker, "Reach"));
    }
}
