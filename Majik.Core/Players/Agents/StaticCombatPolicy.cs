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
    private enum Facts { None = 0, Turn = 1, Declared = 2, Blocks = 4, Group = 8, PlayerDamage = 16 }

    private readonly LegacyCapture _capture;
    private readonly CombatantNouns _nouns;
    private readonly Player _active;
    private readonly bool _turnChanges;
    private readonly bool _readsBlocking;
    private readonly bool _readsDeclarations;
    private readonly bool _separate;
    private readonly bool _readsPlayerDamage;
    private readonly bool _readsTurnHistory;
    private CharacteristicsView? _before;
    private CharacteristicsView? _idle;
    private CharacteristicsView? _attacking;
    private CharacteristicsView? _engaged;
    private BoardPlayer[]? _nextTurnPlayers;
    private bool? _countsPermanents;
    private Dictionary<HashSet<ObjectRef>, CharacteristicsView>? _departures;
    private readonly Dictionary<Permanent, IReadOnlySet<string>> _liveKeywords = new(ReferenceEqualityComparer.Instance);

    private StaticCombatPolicy(LegacyCapture capture, CombatantNouns nouns, Player active, bool turnChanges, Facts facts, bool separate)
    {
        (_capture, _nouns, _active, _turnChanges, _separate) = (capture, nouns, active, turnChanges, separate);
        _readsBlocking = (facts & Facts.Blocks) != 0;
        _readsPlayerDamage = (facts & Facts.PlayerDamage) != 0;
        _readsTurnHistory = (active.Game!.Services.Effects.PlayerFactReads & (GrantMutation.Draws | GrantMutation.SpellsCast)) != 0;
        _readsDeclarations = (facts & (Facts.Declared | Facts.Blocks)) != 0;
    }

    /// <summary>The layer passes this forecast has run: what its cost is made of.</summary>
    internal int Passes { get; private set; }

    internal static bool ReadsDeclaration(ContinuousEffect effect) => FactsOf(effect, nouns: null) != Facts.None;

    private static Facts FactsOf(ContinuousEffect effect, CombatantNouns? nouns) =>
        effect is StaticAbilityEffect and IDefinedEffect { Def.Affects: ViewSelector selector }
            ? selector switch
            {
                SourceSelector source => FactsOf(source.Filter, nouns) | GroupFact(effect, nouns),
                AttachedToSelector attachment => FactsOf(attachment.Filter, nouns),
                ZoneSelector group => FactsOf(group.Filter, nouns) | GroupFact(effect, nouns),
                _ => Facts.None,
            }
            : Facts.None;

    private static Facts GroupFact(ContinuousEffect effect, CombatantNouns? nouns) =>
        StaticGroupPolicy.ReachesOtherCombatants(effect, nouns) ? Facts.Group : Facts.None;

    private static Facts FactsOfCount(ObjectFilter noun, CombatantNouns? nouns) =>
        FactsOf(noun, nouns) & (nouns?.CanName(noun) != false ? (Facts)~0 : ~(Facts.Declared | Facts.Blocks));

    private static Facts FactsOf(ObjectFilter filter, CombatantNouns? nouns) => filter switch
    {
        ObjectFilter.And(var a, var b) => FactsOf(a, nouns) | FactsOf(b, nouns),
        ObjectFilter.Or(var a, var b) => FactsOf(a, nouns) | FactsOf(b, nouns),
        ObjectFilter.Not(var a) => FactsOf(a, nouns),
        ObjectFilter.SourceMatches(var a) => FactsOf(a, nouns),
        ObjectFilter.ReadAsController(var a) => FactsOf(a, nouns),
        ObjectFilter.AttachedToMatching(var host) => FactsOf(host, nouns),
        ObjectFilter.YouControlOne(var noun) => FactsOfCount(noun, nouns),
        ObjectFilter.YouControlSeveral(_, var noun) => FactsOfCount(noun, nouns),
        ObjectFilter.AnyOnTheBattlefield(var noun) => FactsOfCount(noun, nouns),
        ObjectFilter.Blocking or ObjectFilter.IsBlockedNow => Facts.Blocks,
        ObjectFilter.IsTappedNow or ObjectFilter.IsAttackingNow or ObjectFilter.IsAttackingAlone => Facts.Declared,
        ObjectFilter.InYourTurn or ObjectFilter.InAnotherTurn or ObjectFilter.NoSpellCastByYouThisTurn
            or ObjectFilter.TurnCountAtLeast { CanProject: true } => Facts.Turn,
        ObjectFilter.PlayerCount { Condition.Measure: Definitions.ConditionDef.CountMeasure.Life or Definitions.ConditionDef.CountMeasure.Poison }
            or ObjectFilter.YouHavePoison => Facts.PlayerDamage,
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
        var nouns = new CombatantNouns(effects, game.Players, turnChanges);
        var facts = Facts.None;
        foreach (var effect in effects.RegisteredEffects) facts |= FactsOf(effect, nouns);
        var needsDeclaration = (facts & (Facts.Declared | Facts.Blocks)) != 0 || turnChanges && (facts & Facts.Turn) != 0;
        var needsPlayerDamage = (facts & Facts.PlayerDamage) != 0
            && StaticGroupPolicy.HasEarlyDamage(game.Players, active, turnChanges);
        if (!needsDeclaration && !needsPlayerDamage && ((facts & Facts.Group) == 0
            || !StaticGroupPolicy.NeedsDepartureForecast(effects.RegisteredEffects, game.Players, active, turnChanges, nouns))) return null;
        var capture = LegacyBoard.CaptureForCombat(game);
        return new(capture, nouns, active, turnChanges, facts,
            separate && DeclarationReach.EndsAtItsOwnPermanent(capture, nouns));
    }

    // CR 508.1f, 704.5f-g: before any attack trigger can save it, a creature may lose the toughness
    // that kept it alive. Only discard a candidate early when its forecast is independent of other attackers.
    internal static IReadOnlyList<Permanent> SurvivingAttacks(Player player, IReadOnlyList<Permanent> candidates)
    {
        if (For(player, forecastAttack: true) is not { _separate: true, _readsDeclarations: true } forecast)
            return candidates;
        return candidates.Where(creature => !forecast.DiesWhenAttacking(creature)).ToArray();
    }

    private bool DiesWhenAttacking(Permanent creature)
    {
        var attack = After([creature]);
        var loss = attack.SizeDelta(creature).Toughness;
        if (loss >= 0) return false;
        var toughness = creature.GetEffectiveToughness() + loss;
        return toughness <= 0 || creature.MarkedDamage >= toughness && !attack.Has(creature, "Indestructible");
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
                Tapped = attacks && !row.Attacking ? !VigilanceBeforeDeclaration(attacker!) : row.Tapped,
                Blocking = row.Blocking || blocksNow,
                Blocked = row.Blocked || blockedNow,
                BlockedAttackers = blocksNow ? [.. blocking![row.Ref]] : row.BlockedAttackers,
            });
        }
        return rows;
    }

    private bool VigilanceBeforeDeclaration(Permanent attacker)
    {
        if (_turnChanges && Idle.TryGet(attacker.Ref, out var now) && Before.TryGet(attacker.Ref, out var was)
            && now.HasKeyword("Vigilance") != was.HasKeyword("Vigilance"))
            return now.HasKeyword("Vigilance");
        return CombatAbilities.HasVigilance(attacker);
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

    private CharacteristicsView Pass(IEnumerable<BoardObject> objects, bool turn = true, IEnumerable<BoardPlayer>? players = null)
    {
        Passes++;
        players ??= turn && _turnChanges && _readsTurnHistory
            ? _nextTurnPlayers ??= [.. _capture.Board.Players.Select(StaticPlayerPolicy.StartTurn)]
            : _capture.Board.Players;
        return LayerEngine.Compute(new BoardState(objects, players)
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

        internal StaticPlayerPolicy.DamageFacts? TrackPlayerDamage() =>
            policy._readsPlayerDamage ? new() : null;

        internal Projection AfterDamage(StaticPlayerPolicy.DamageFacts? damage)
        {
            if (damage is not { Changed: true }) return this;
            var view = own ?? (policy._readsDeclarations ? policy.PassOf(attackers, blocks) : policy.Idle);
            return new(policy, attackers, blocks, policy.Pass(view.Board.Objects, players: view.Board.Players.Select(damage.Apply)));
        }

        // CR 510.4, 704.5g, 611.3b. An effect can end before the regular damage step.
        internal Projection Without(IReadOnlySet<Permanent> departed)
        {
            var refs = departed.Select(creature => creature.Ref).ToHashSet();
            if (own is null)
            {
                policy._countsPermanents ??= DeclarationReach.CountsPermanents(policy._capture, policy._nouns);
                if (policy._countsPermanents == false && !DeclarationReach.ReachesOthers(policy._capture, refs)) return this;
            }
            if (own is null && !policy._readsDeclarations)
                return new(policy, attackers, blocks, policy.WithoutDeclarations(refs));
            var rows = own is null ? policy.Declared(attackers, blocks, out _) : (IEnumerable<BoardObject>)own.Board.Objects;
            var left = rows.Where(row => !refs.Contains(row.Ref)).ToList();
            // The last attacker left is attacking alone from here on (CR 506.5).
            var last = left.FindIndex(row => row.Attacking);
            if (last >= 0 && left.FindIndex(last + 1, row => row.Attacking) < 0) left[last] = left[last] with { AttackingAlone = true };
            return new(policy, attackers, blocks, policy.Pass(left, players: own is null ? null : own.Board.Players));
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
            var duel = BlockKeywordForecast.ForPair(attacker, blocker);
            var baseAttackToughness = attackToughness;
            var baseBlockToughness = blocker.GetEffectiveToughness() + blocking.SizeDelta(blocker).Toughness;
            var baseBlockDamage = blocking.Damage(blocker);
            attackToughness = duel.AttackToughness(attacker, baseAttackToughness);
            var blockToughness = duel.BlockToughness(blocker, baseBlockToughness);
            var attackFirst = duel.Attacker.FirstStrike || blocking.Has(attacker, "First strike") || blocking.Has(attacker, "Double strike");
            var blockFirst = duel.Blocker.FirstStrike || blocking.Has(blocker, "First strike") || blocking.Has(blocker, "Double strike");
            var firstIn = blockFirst ? duel.BlockDamage(blocker, baseAttackToughness, baseBlockDamage, baseBlockToughness) : 0;
            var firstOut = attackFirst ? duel.AttackDamage(attacker, attackDamage, baseAttackToughness, baseBlockToughness) : 0;
            var next = blocking;
            if ((firstIn > 0 || firstOut > 0) && blocking.TrackPlayerDamage() is { } facts)
            {
                facts.Add(blocker.Controller, null, firstIn, blocking.Has(blocker, "Lifelink"), infect: false);
                facts.Add(attacker.Controller, null, firstOut, blocking.Has(attacker, "Lifelink"), infect: false);
                next = blocking.AfterDamage(facts);
                baseAttackToughness += next.SizeDelta(attacker).Toughness - blocking.SizeDelta(attacker).Toughness;
                baseBlockToughness += next.SizeDelta(blocker).Toughness - blocking.SizeDelta(blocker).Toughness;
                attackToughness = duel.AttackToughness(attacker, baseAttackToughness);
                blockToughness = duel.BlockToughness(blocker, baseBlockToughness);
            }
            var attackerDies = next.Kills(blocker, attacker, firstIn, attackToughness);
            var blockerDies = next.Kills(attacker, blocker, firstOut, blockToughness);
            if (attackerDies || blockerDies) return attackerDies && !blockerDies;
            var regularIn = !blockFirst || next.Has(blocker, "Double strike")
                ? duel.BlockDamage(blocker, baseAttackToughness, next.Damage(blocker), baseBlockToughness) : 0;
            var regularOut = !attackFirst || next.Has(attacker, "Double strike")
                ? duel.AttackDamage(attacker, attackDamage + next.Damage(attacker) - blocking.Damage(attacker),
                    baseAttackToughness, baseBlockToughness) : 0;
            return next.Kills(blocker, attacker, firstIn + regularIn, attackToughness)
                && !next.Kills(attacker, blocker, firstOut + regularOut, blockToughness);
        }

        private bool Kills(Permanent by, Permanent target, int damage, int toughness) =>
            toughness <= 0 || !Has(target, "Indestructible")
                && (damage + target.MarkedDamage >= toughness || damage > 0 && Has(by, "Deathtouch"));

        internal bool CanBlock(Permanent blocker, Permanent attacker, ContinuousEffectsService? effects) =>
            BlockLegality.CanBlock(blocker, attacker, effects, Has(attacker, "Flying"),
                Has(blocker, "Flying") || Has(blocker, "Reach"));
    }
}
