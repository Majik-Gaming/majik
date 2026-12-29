using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Public combat characteristics after declaring attackers or blockers (CR 508.1, 509.1, 613.6).
/// The live declaration still decides which proposals are legal.
/// <para>A search asks about hundreds of attacks on one board. While a declaration changes nothing but the creature that
/// makes it (<see cref="DeclarationReach"/>), three layer passes answer all of them: nobody declared, every creature
/// attacking, every creature attacking or blocking. Otherwise each declaration has its own pass.</para></summary>
internal sealed class StaticCombatPolicy
{
    [Flags]
    private enum Facts { None = 0, Turn = 1, Declared = 2, Blocks = 4, Group = 8 }

    private readonly LegacyCapture _capture;
    private readonly Player _active;
    private readonly bool _turnChanges;
    private readonly bool _readsBlocking;
    private readonly bool _readsDeclarations;
    private readonly bool _separate;
    private CharacteristicsView? _before;
    private CharacteristicsView? _idle;
    private CharacteristicsView? _attacking;
    private CharacteristicsView? _engaged;
    private bool? _countsPermanents;
    private Dictionary<HashSet<ObjectRef>, CharacteristicsView>? _departures;
    private readonly Dictionary<Permanent, IReadOnlySet<string>> _liveKeywords = new(ReferenceEqualityComparer.Instance);

    private StaticCombatPolicy(LegacyCapture capture, Player active, bool turnChanges, Facts facts, bool separate)
    {
        (_capture, _active, _turnChanges, _separate) = (capture, active, turnChanges, separate);
        _readsBlocking = (facts & Facts.Blocks) != 0;
        _readsDeclarations = (facts & (Facts.Declared | Facts.Blocks)) != 0;
    }

    /// <summary>The layer passes this forecast has run: what its cost is made of.</summary>
    internal int Passes { get; private set; }

    internal static bool ReadsDeclaration(ContinuousEffect effect) => FactsOf(effect) != Facts.None;

    private static Facts FactsOf(ContinuousEffect effect) =>
        effect is StaticAbilityEffect and IDefinedEffect { Def.Affects: ViewSelector selector }
            ? selector switch
            {
                SourceSelector source => FactsOf(source.Filter),
                AttachedToSelector attachment => FactsOf(attachment.Filter),
                ZoneSelector group => FactsOf(group.Filter) | (StaticGroupPolicy.ReachesOtherCombatants(effect) ? Facts.Group : Facts.None),
                _ => Facts.None,
            }
            : Facts.None;

    private static Facts FactsOf(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var a, var b) => FactsOf(a) | FactsOf(b),
        ObjectFilter.Or(var a, var b) => FactsOf(a) | FactsOf(b),
        ObjectFilter.Not(var a) => FactsOf(a),
        ObjectFilter.SourceMatches(var a) => FactsOf(a),
        ObjectFilter.Blocking or ObjectFilter.IsBlockedNow => Facts.Blocks,
        ObjectFilter.IsTappedNow or ObjectFilter.IsAttackingNow or ObjectFilter.IsAttackingAlone => Facts.Declared,
        ObjectFilter.InYourTurn or ObjectFilter.InAnotherTurn => Facts.Turn,
        _ => Facts.None,
    };

    /// <summary>The forecast for <paramref name="player"/>'s attack, or null when no declaration can change a
    /// characteristic: no such ability is in play, or each one asks only whose turn it is and that is known.</summary>
    /// <param name="separate">Off: a pass for each declaration, which the tests hold the shared passes against.</param>
    internal static StaticCombatPolicy? For(Player player, bool forecastAttack = false, bool separate = true)
    {
        if (player.Game is not { Services.Effects.HasStaticCombatCharacteristics: true } game) return null;
        var effects = game.Services.Effects;
        var active = forecastAttack ? player : effects.ActivePlayer ?? player;
        var turnChanges = !ReferenceEquals(active, effects.ActivePlayer);
        var facts = Facts.None;
        foreach (var effect in effects.RegisteredEffects) facts |= FactsOf(effect);
        var needsDeclaration = (facts & (Facts.Declared | Facts.Blocks)) != 0 || turnChanges && (facts & Facts.Turn) != 0;
        if (!needsDeclaration && ((facts & Facts.Group) == 0
            || !StaticGroupPolicy.NeedsDepartureForecast(effects.RegisteredEffects, game.Players, active, turnChanges))) return null;
        var capture = LegacyBoard.CaptureForCombat(game);
        return new(capture, active, turnChanges, facts,
            separate && DeclarationReach.EndsAtItsOwnPermanent(capture));
    }

    internal Projection After(IReadOnlyList<Permanent> attackers, BlockPlan? blocks = null) =>
        new(this, attackers, _readsBlocking ? blocks : null, _separate ? null : PassOf(attackers, blocks));

    // The board stands still while a decision is weighed, and one search asks for these thousands of times.
    private IReadOnlySet<string>? LiveKeywords(Permanent permanent)
    {
        if (_liveKeywords.TryGetValue(permanent, out var known)) return known;
        if (permanent.ActiveEffects is not { } effects) return null;
        _liveKeywords.Add(permanent, known = effects.EffectiveKeywords(permanent));
        return known;
    }

    private CharacteristicsView Before => _before ??= Pass(_capture.Board.Objects, turn: false);

    private CharacteristicsView Idle => _idle ??= _turnChanges ? Pass(_capture.Board.Objects) : Before;

    private CharacteristicsView Attacking => _attacking ??= _readsDeclarations ? Everyone(blocks: false) : Idle;

    private CharacteristicsView Engaged => _engaged ??= Everyone(blocks: true);

    // Each permanent of the active player attacks, and with blocks each one is blocked and all the others block.
    // Read the row of a permanent that makes that declaration, and no other.
    private CharacteristicsView Everyone(bool blocks)
    {
        var attackers = new List<Permanent>();
        List<BlockerDeclaration>? declared = blocks ? [] : null;
        foreach (var player in _active.Game!.Players)
            foreach (var card in player.Zones.Battlefield.CardsView)
            {
                if (card is not Permanent permanent) continue;
                if (ReferenceEquals(permanent.Controller, _active)) attackers.Add(permanent);
                else declared?.Add(new(permanent, permanent));
            }
        if (declared is not null)
            foreach (var attacker in attackers) declared.Add(new(attacker, attacker));
        return PassOf(attackers, declared is null ? null : new BlockPlan(declared));
    }

    private CharacteristicsView PassOf(IReadOnlyList<Permanent> attackers, BlockPlan? blocks)
    {
        var rows = Declared(attackers, blocks, out var changed);
        return changed ? Pass(rows) : Idle;
    }

    private List<BoardObject> Declared(IReadOnlyList<Permanent> attackers, BlockPlan? blocks, out bool changed)
    {
        changed = false;
        var attacking = attackers.ToDictionary(p => p.Ref);
        var attacksAlone = attackers.Count == 1 && !_capture.Board.Objects.Any(row => row.Attacking && !attacking.ContainsKey(row.Ref));
        var blocking = _readsBlocking ? blocks?.Blockers.ToLookup(d => d.Blocker.Ref, d => d.Attacker.Ref) : null;
        var blocked = _readsBlocking ? blocks?.Blockers.Select(d => d.Attacker.Ref).ToHashSet() : null;
        var rows = new List<BoardObject>(_capture.Board.Objects.Length);
        foreach (var row in _capture.Board.Objects)
        {
            var attacks = attacking.TryGetValue(row.Ref, out var attacker);
            var blocksNow = !attacks && blocking?.Contains(row.Ref) == true;
            var blockedNow = blocked?.Contains(row.Ref) == true && !blocksNow;
            if (!(attacks && !row.Attacking) && !(blocksNow && !row.Blocking) && !(blockedNow && !row.Blocked))
            {
                rows.Add(row);
                continue;
            }
            changed = true;
            // Attacking taps an untapped creature unless it already has vigilance before declaration (CR 508.1f).
            rows.Add(row with
            {
                Attacking = row.Attacking || attacks,
                AttackingAlone = row.Attacking ? row.AttackingAlone : attacks && attacksAlone,
                Tapped = attacks && !row.Attacking ? !CombatAbilities.HasVigilance(attacker!) : row.Tapped,
                Blocking = row.Blocking || blocksNow,
                Blocked = row.Blocked || blockedNow,
                BlockedAttackers = blocksNow ? [.. blocking![row.Ref]] : row.BlockedAttackers,
            });
        }
        return rows;
    }

    // No characteristic asks who attacks or blocks: only who has left tells two of these boards apart.
    private CharacteristicsView WithoutDeclarations(HashSet<ObjectRef> departed)
    {
        _departures ??= new(HashSet<ObjectRef>.CreateSetComparer());
        if (_departures.TryGetValue(departed, out var known)) return known;
        var left = Pass(_capture.Board.Objects.Where(row => !departed.Contains(row.Ref)));
        _departures.Add(departed, left);
        return left;
    }

    private CharacteristicsView Pass(IEnumerable<BoardObject> objects, bool turn = true)
    {
        Passes++;
        return LayerEngine.Compute(new BoardState(objects, _capture.Board.Players)
        {
            ActivePlayer = turn ? _active.Ref : _capture.Board.ActivePlayer,
            CreatureTypes = _capture.Board.CreatureTypes,
            TeamsByPlayer = _capture.Board.TeamsByPlayer,
            HiddenZoneCounts = _capture.Board.HiddenZoneCounts,
        }, _capture.Effects);
    }

    internal sealed class Projection(StaticCombatPolicy policy, IReadOnlyList<Permanent> attackers, BlockPlan? blocks,
        CharacteristicsView? own)
    {
        /// <summary>What the answers about an attacker and a creature that doesn't block yet hang on: the same for every
        /// attack of a forecast with shared passes, so a pair judged for one attack is judged for all of them.</summary>
        internal object PairKey => own is null ? policy : this;

        internal Projection WithBlocks(BlockPlan plan) => policy._readsBlocking && plan.Blockers.Count != 0
            ? policy.After(attackers, plan) : this;

        // CR 510.4, 704.5g, 611.3b. An effect can end before the regular damage step.
        internal Projection Without(IReadOnlySet<Permanent> departed)
        {
            var refs = departed.Select(creature => creature.Ref).ToHashSet();
            if (own is null)
            {
                policy._countsPermanents ??= DeclarationReach.CountsPermanents(policy._capture);
                if (policy._countsPermanents == false && !DeclarationReach.ReachesOthers(policy._capture, refs)) return this;
            }
            if (own is null && !policy._readsDeclarations)
                return new(policy, attackers, blocks, policy.WithoutDeclarations(refs));
            var rows = own is null ? policy.Declared(attackers, blocks, out _) : (IEnumerable<BoardObject>)own.Board.Objects;
            var left = rows.Where(row => !refs.Contains(row.Ref)).ToList();
            // The last attacker left is attacking alone from here on (CR 506.5).
            var last = left.FindIndex(row => row.Attacking);
            if (last >= 0 && left.FindIndex(last + 1, row => row.Attacking) < 0) left[last] = left[last] with { AttackingAlone = true };
            return new(policy, attackers, blocks, policy.Pass(left));
        }

        private CharacteristicsView After(Permanent permanent)
        {
            if (own is not null) return own;
            var attacks = false;
            for (var i = 0; i < attackers.Count && !attacks; i++) attacks = ReferenceEquals(attackers[i], permanent);
            if (blocks is not null)
                for (var i = 0; i < blocks.Blockers.Count; i++)
                    if (ReferenceEquals(attacks ? blocks.Blockers[i].Attacker : blocks.Blockers[i].Blocker, permanent))
                        return policy.Engaged;
            return attacks ? policy.Attacking : policy.Idle;
        }

        private bool Changes(Permanent permanent, out ObjectCharacteristics was, out ObjectCharacteristics now)
        {
            was = now = ObjectCharacteristics.Blank;
            var after = After(permanent);
            var before = policy.Before;
            return !ReferenceEquals(after, before) && after.TryGet(permanent.Ref, out now) && before.TryGet(permanent.Ref, out was);
        }

        // Keep live results for characteristics the hypothetical board didn't change. Legacy effects may not be data.
        internal bool Has(Permanent permanent, string keyword)
        {
            if (Changes(permanent, out var was, out var now) && now.HasKeyword(keyword) != was.HasKeyword(keyword))
                return now.HasKeyword(keyword);
            return policy.LiveKeywords(permanent)?.Contains(keyword) ?? permanent.HasEffectiveKeyword(keyword);
        }

        internal (int Power, int Toughness) SizeDelta(Permanent permanent) =>
            Changes(permanent, out var was, out var now)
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
            var blocking = policy._readsBlocking ? WithBlocks(new BlockPlan([new(blocker, attacker)])) : this;
            // CR 702.25a: flanking has resolved before damage. A blocker it leaves without toughness is gone and deals none.
            var flanking = BlockKeywordForecast.FlankingLoss(attacker, blocker);
            var blockDamage = Math.Max(0, blocking.Damage(blocker) - flanking);
            var blockToughness = blocker.GetEffectiveToughness() + blocking.SizeDelta(blocker).Toughness - flanking;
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
