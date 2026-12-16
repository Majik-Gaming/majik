using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Combat;

using AgentAttack = Majik.Core.Players.Agents.AttackerDeclaration;
using BlockPlan = Majik.Core.Players.Agents.BlockPlan;
using CombatPlan = Majik.Core.Players.Agents.CombatPlan;

/// <summary>
/// CR 508.1 / 509.1 — the legality of a whole attack or block declaration:
/// the restrictions and requirements behind <see cref="AttackRequest.Check"/>
/// and <see cref="BlockRequest.Check"/>, the one judge of a declaration
/// whatever kind of seat made it.
/// <para>
/// A declaration is legal when it disobeys no restriction (CR 508.1c,
/// 509.1b) and obeys the maximum number of requirements that any declaration
/// disobeying no restriction could obey (CR 508.1d, 509.1c). Requirements are
/// obeyed only as far as the restrictions allow: a lone creature that must
/// attack but can't attack alone stays home when nothing can attack beside
/// it, and a creature that can't block alone need not block a Lure-style
/// attacker when nothing else can block.
/// </para>
/// <para>
/// Restrictions known here. Attacks: the creature is eligible (CR 508.1a),
/// declared once, not under a "can't attack" effect, attacks a legal defender
/// (CR 508.1b) that no restriction between the two forbids (CR 802.3a), and
/// "can't attack alone" (CR 506.5). Blocks: the blocker is
/// eligible and each distinct attacker it blocks fits its capacity (CR 509.1a); each pair obeys
/// <see cref="BlockLegality.CanBlock"/>; each blocked attacker has at least
/// <see cref="MinBlockers"/> blockers; "can't block alone" (CR 506.5).
/// Requirements known here. Attacks: "attacks each combat if able" (one per
/// creature) and requirements about whom a creature attacks
/// (<see cref="AttackRequirement"/>, CR 802.3a); a creature that could obey one
/// only by paying a cost is not required to (CR 508.1d). Blocks: "all creatures able to block this creature
/// do so" and "this creature blocks each attacker if able" (CR 509.1c).
/// </para>
/// Each check returns the reason a declaration is illegal, or null.
/// </summary>
public static class CombatDeclarationRules
{
    /// <summary>"This creature can't attack alone." (CR 506.5)</summary>
    public const string CantAttackAloneKeyword = "CantAttackAlone";

    /// <summary>"This creature can't block alone." (CR 506.5)</summary>
    public const string CantBlockAloneKeyword = "CantBlockAlone";

    // ------------------------------------------------------------------
    // Attacks
    // ------------------------------------------------------------------

    // CR 508.1a-c. Rebuild from the current battlefield, including
    // creatures that became eligible when a restriction left the game.
    internal static IReadOnlyList<Permanent> EligibleAttackers(
        Player attacker, IReadOnlyList<Player> players, ContinuousEffectsService? effects)
    {
        var answers = DeclarationAnswers.ForOneOffer();
        IReadOnlyList<object>? defenders = null;
        var eligible = new List<Permanent>();
        foreach (var card in attacker.Zones.Battlefield.CardsView)
            if (card is Permanent creature && AttackerReason(creature, attacker, effects, ref answers) is null
                && DefendersFor(creature, defenders ??= LegalDefenders(attacker, players), effects).Count > 0)
                eligible.Add(creature);
        return eligible;
    }

    /// <summary>Why <paramref name="creature"/> can't be declared as an
    /// attacker by <paramref name="active"/>, or null when it can.</summary>
    public static string? AttackerReason(Permanent creature, Player active, ContinuousEffectsService? effects)
    {
        var single = default(DeclarationAnswers);
        return AttackerReason(creature, active, effects, ref single);
    }

    private static string? AttackerReason(Permanent creature, Player active, ContinuousEffectsService? effects,
        ref DeclarationAnswers answers)
    {
        if (!ReferenceEquals(creature.Controller, active)) return "you don't control it";
        if (creature.Zone != ZoneType.Battlefield) return "it is not on the battlefield";
        return BlockLegality.CanAttack(creature, out var reason, effects, ref answers) ? null : reason;
    }

    /// <summary>CR 508.1c — an effect says <paramref name="creature"/> can't
    /// attack. The rest of <see cref="AttackerReason"/> (untapped, no
    /// summoning sickness, no defender) is what makes a creature eligible, so
    /// a declaration checked against an eligible list needs only this.</summary>
    public static bool ForbiddenToAttack(Permanent creature, ContinuousEffectsService? effects)
    {
        var single = default(DeclarationAnswers);
        return ForbiddenToAttack(creature, effects, ref single);
    }

    private static bool ForbiddenToAttack(Permanent creature, ContinuousEffectsService? effects, ref DeclarationAnswers answers) =>
        (effects ?? creature.ActiveEffects)?.HasRestriction(creature, CombatRestriction.CannotAttack, ref answers) == true;

    /// <summary>CR 508.1b — the players, planeswalkers and battles
    /// <paramref name="active"/> may attack: each opponent still in the game,
    /// and each planeswalker an opponent controls.</summary>
    public static IReadOnlyList<object> LegalDefenders(Player active, IEnumerable<Player> players)
    {
        var validator = new CombatValidator();
        var result = new List<object>();
        foreach (var p in players)
        {
            if (validator.CanAttackPlayer(p, active)) result.Add(p);
            var cards = p.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Permanent permanent) continue;
                if (permanent.IsBattle)
                {
                    if (Services.BattleProtection.Protector(permanent) is { } protector
                        && validator.CanAttackPlayer(protector, active)) result.Add(permanent);
                }
                else if (validator.CanAttackPlaneswalker(permanent, active)) result.Add(permanent);
            }
        }
        return result;
    }

    /// <summary>CR 508.1b, 802.3a — what among <paramref name="defenders"/>
    /// <paramref name="creature"/> may attack: all of them, less the ones a
    /// restriction between the two forbids.</summary>
    public static IReadOnlyList<object> DefendersFor(
        Permanent creature, IReadOnlyList<object> defenders, ContinuousEffectsService? effects) =>
        (effects ?? creature.ActiveEffects)?.AllowedAttackDefenders(creature, defenders) ?? defenders;

    /// <summary>CR 508.1d — how many attack requirements
    /// <paramref name="creature"/> obeys by attacking
    /// <paramref name="defender"/>: its "attacks each combat if able", and each
    /// requirement about whom it attacks.</summary>
    public static int RequirementsObeyed(
        Permanent creature, object defender, AttackRestrictionRegistry? restrictions) =>
        (CombatAbilities.MustAttackEachCombat(creature) ? 1 : 0)
        + (restrictions?.RequirementsObeyed(creature, defender) ?? 0);

    /// <summary>CR 508.1d — a defender <paramref name="creature"/> may attack
    /// without paying a cost (no attack tax such as Ghostly Prison protects
    /// it), the first of those that obey the most requirements; null when every
    /// defender it may attack asks for a cost. With no such defender, 0
    /// requirements.</summary>
    private static (object? Defender, int Obeyed) BestFreeDefender(
        Permanent creature, IReadOnlyList<object> defenders, ContinuousEffectsService? effects,
        AttackRestrictionRegistry? restrictions)
    {
        object? best = null;
        var most = 0;
        var allowed = DefendersFor(creature, defenders, effects);
        for (var i = 0; i < allowed.Count; i++)
        {
            var d = allowed[i];
            if (restrictions is not null && restrictions.CostToAttack(creature, d) > 0) continue;
            var obeyed = RequirementsObeyed(creature, d, restrictions);
            if (best is null || obeyed > most) (best, most) = (d, obeyed);
        }
        return (best, most);
    }

    /// <summary>CR 508.1d — the creatures among <paramref name="eligible"/>
    /// that have an attack requirement they can obey: not under a "can't
    /// attack" effect, and able to attack a defender that obeys it without
    /// paying a cost (a creature that could attack only by paying a cost is not
    /// required to, CR 508.1d).</summary>
    public static IReadOnlyList<Permanent> MustAttack(
        IReadOnlyList<Permanent> eligible, Player active, IEnumerable<Player> players,
        ContinuousEffectsService? effects, AttackRestrictionRegistry? restrictions) =>
        MustAttack(eligible, LegalDefenders(active, players), effects, restrictions);

    internal static IReadOnlyList<Permanent> MustAttack(
        IReadOnlyList<Permanent> eligible, IReadOnlyList<object> defenders, ContinuousEffectsService? effects,
        AttackRestrictionRegistry? restrictions)
    {
        if (eligible.Count == 0) return [];
        var answers = DeclarationAnswers.ForOneOffer();
        var hasRegisteredRequirements = restrictions is { RequirementCount: > 0 };
        var required = new List<Permanent>();
        HashSet<Permanent>? seen = null;
        foreach (var creature in eligible)
        {
            if (!hasRegisteredRequirements && !CombatAbilities.MustAttackEachCombat(creature)) continue;
            if (ForbiddenToAttack(creature, effects, ref answers)
                || BestFreeDefender(creature, defenders, effects, restrictions).Obeyed == 0) continue;
            if ((seen ??= new(ReferenceEqualityComparer.Instance)).Add(creature)) required.Add(creature);
        }
        return required;
    }

    /// <summary>
    /// CR 508.1d — the most attack requirements a declaration that breaks no
    /// restriction can obey: each creature's best, added up, except that a
    /// lone required creature that can't attack alone (CR 506.5) obeys its
    /// requirements only if another creature can attack beside it without a
    /// cost.
    /// </summary>
    public static int MaxAttackRequirements(
        IReadOnlyList<Permanent> eligible, Player active, IEnumerable<Player> players,
        ContinuousEffectsService? effects, AttackRestrictionRegistry? restrictions)
    {
        var defenders = LegalDefenders(active, players);
        var must = MustAttack(eligible, defenders, effects, restrictions);
        return MaxAttackRequirements(eligible, defenders, must, effects, restrictions);
    }

    internal static int MaxAttackRequirements(
        IReadOnlyList<Permanent> eligible, IReadOnlyList<object> defenders, IReadOnlyList<Permanent> must,
        ContinuousEffectsService? effects, AttackRestrictionRegistry? restrictions)
    {
        if (must.Count == 1 && HasMarker(must[0], CantAttackAloneKeyword)
            && Companion(must[0], eligible, defenders, effects, restrictions) is null)
        {
            return 0;
        }
        var total = 0;
        foreach (var creature in must)
            total = checked(total + BestFreeDefender(creature, defenders, effects, restrictions).Obeyed);
        return total;
    }

    /// <summary>Another creature that can attack beside
    /// <paramref name="lone"/> without a cost, and the defender it attacks.</summary>
    private static AgentAttack? Companion(
        Permanent lone, IReadOnlyList<Permanent> eligible, IReadOnlyList<object> defenders,
        ContinuousEffectsService? effects, AttackRestrictionRegistry? restrictions)
    {
        var answers = DeclarationAnswers.ForOneOffer();
        foreach (var c in eligible)
        {
            if (ReferenceEquals(c, lone) || ForbiddenToAttack(c, effects, ref answers)) continue;
            if (BestFreeDefender(c, defenders, effects, restrictions).Defender is { } d) return new AgentAttack(c, d);
        }
        return null;
    }

    /// <summary>
    /// Why the attack <paramref name="plan"/> is illegal, or null when it is
    /// legal (CR 508.1): it breaks no restriction (see the class summary), and
    /// it obeys as many requirements as
    /// <see cref="MaxAttackRequirements"/> allows (CR 508.1d).
    /// A declaration is judged through <see cref="AttackRequest.Check"/>, which
    /// also holds it to its costs.
    /// </summary>
    public static string? ValidateAttacks(
        CombatPlan plan, IReadOnlyList<Permanent> eligible, Player active,
        IEnumerable<Player> players, ContinuousEffectsService? effects, AttackRestrictionRegistry? restrictions)
    {
        var defenders = LegalDefenders(active, players);
        if (AttackRestrictionBroken(plan, eligible, active, defenders, effects) is { } broken) return broken;

        var obeyed = plan.Attackers.Sum(d => RequirementsObeyed(d.Attacker, d.DefendingPlayerOrPlaneswalker, restrictions));
        var must = MustAttack(eligible, defenders, effects, restrictions);
        var max = MaxAttackRequirements(eligible, defenders, must, effects, restrictions);
        if (obeyed >= max) return null;

        if (must.Count == 1 && HasMarker(must[0], CantAttackAloneKeyword))
            return $"{must[0].Name} must attack if able and can't attack alone: another creature must attack with it (CR 506.5, 508.1d).";
        var declared = new HashSet<Permanent>(plan.Attackers.Select(d => d.Attacker), ReferenceEqualityComparer.Instance);
        var missing = must.Where(c => !declared.Contains(c)).Select(c => c.Name).ToList();
        return missing.Count > 0
            ? $"{string.Join(", ", missing)} must attack if able (CR 508.1d)."
            : $"This attack obeys {obeyed} of the {max} attack requirements it can obey: " +
              $"{string.Join(", ", must.Select(c => c.Name))} must attack the player required if able (CR 508.1d, 802.3a).";
    }

    private static string? AttackRestrictionBroken(
        CombatPlan plan, IReadOnlyList<Permanent> eligible, Player active, IReadOnlyList<object> defenders,
        ContinuousEffectsService? effects)
    {
        var answers = DeclarationAnswers.ForOneOffer();
        var seen = new HashSet<Permanent>(ReferenceEqualityComparer.Instance);
        foreach (var d in plan.Attackers)
        {
            var c = d.Attacker;
            if (!seen.Add(c)) return $"{c.Name} is declared as an attacker more than once (CR 508.1a).";
            var defender = d.DefendingPlayerOrPlaneswalker;
            // The offer can omit an otherwise eligible creature that has no defender.
            // It still gets the rule's reason if its controller tries to declare it (CR 508.1c).
            var offered = eligible.Contains(c);
            if (!offered && AttackerReason(c, active, effects, ref answers) is not null) return $"{c.Name} can't attack (CR 508.1a).";
            if (ForbiddenToAttack(c, effects, ref answers)) return $"{c.Name} can't attack: an effect says it can't attack (CR 508.1c).";
            if (!defenders.Contains(defender))
                return $"{c.Name} can't attack {Name(defender)} (CR 508.1b).";
            if ((effects ?? c.ActiveEffects)?.ForbiddenAttack(c, defender) is { } rule)
                return DescribeAttackRefusal(c, defender, rule);
            if (!offered) return $"{c.Name} can't attack (CR 508.1a).";
        }
        if (plan.Attackers.Count == 1 && HasMarker(plan.Attackers[0].Attacker, CantAttackAloneKeyword))
            return $"{plan.Attackers[0].Attacker.Name} can't attack alone (CR 506.5, 508.1c).";
        return null;
    }

    private static string DescribeAttackRefusal(Permanent attacker, object defender, ContinuousEffect effect)
    {
        var source = effect is IDefinedEffect { Anchor: { } anchor } ? BlockRefusal.Seen(anchor) : effect.Description;
        var condition = DefinedEffects.RuleOf(effect) is RuleChange.ForbidsAttack rule ? rule.When : ObjectFilter.Any;
        var requirement = condition switch
        {
            ObjectFilter.AnyObject => "",
            ObjectFilter.Not not => $" unless {AttackCondition(not.A)}",
            _ => $" if {AttackCondition(condition)}",
        };
        return $"{BlockRefusal.Seen(attacker)} can't attack {Name(defender)}: {source} forbids this attack{requirement} (CR 508.1c, 802.3a).";
    }

    private static string AttackCondition(ObjectFilter filter) => filter switch
    {
        ObjectFilter.ReadAs { Who: var who, Condition: ObjectFilter.YouControlOne f } when who == PlayerRef.DefendingPlayer =>
            $"the defending player controls a permanent that {BlockRefusal.Clause(f.Matching)}",
        ObjectFilter.YouControlOne f => $"you control a permanent that {BlockRefusal.Clause(f.Matching)}",
        _ => $"the creature {BlockRefusal.Clause(filter)}",
    };

    /// <summary>
    /// The nearest legal attack to <paramref name="plan"/>, for a seat whose
    /// declaration was illegal: illegal and repeated attackers are dropped, an
    /// attacker aimed at something it can't attack attacks the first thing it
    /// can, the creatures with requirements are added or sent where they obey
    /// the most without a cost, and a lone creature that can't attack alone
    /// gets a companion when it must attack and one can attack for free, or
    /// else stays home. The result always passes <see cref="ValidateAttacks"/>.
    /// </summary>
    public static CombatPlan RepairAttacks(
        CombatPlan plan, IReadOnlyList<Permanent> eligible, Player active,
        IEnumerable<Player> players, ContinuousEffectsService? effects, AttackRestrictionRegistry? restrictions)
    {
        var defenders = LegalDefenders(active, players);
        var must = MustAttack(eligible, defenders, effects, restrictions);
        var answers = DeclarationAnswers.ForOneOffer();
        var seen = new HashSet<Permanent>(ReferenceEqualityComparer.Instance);
        var kept = new List<AgentAttack>();
        foreach (var d in plan.Attackers)
        {
            if (!eligible.Contains(d.Attacker) || ForbiddenToAttack(d.Attacker, effects, ref answers)
                || !seen.Add(d.Attacker)) continue;
            var legal = DefendersFor(d.Attacker, defenders, effects);
            if (must.Contains(d.Attacker))
            {
                var (best, most) = BestFreeDefender(d.Attacker, defenders, effects, restrictions);
                var obeys = legal.Contains(d.DefendingPlayerOrPlaneswalker)
                    && RequirementsObeyed(d.Attacker, d.DefendingPlayerOrPlaneswalker, restrictions) >= most;
                kept.Add(obeys ? d : d with { DefendingPlayerOrPlaneswalker = best! });
            }
            else if (legal.Contains(d.DefendingPlayerOrPlaneswalker)) kept.Add(d);
            else if (legal.Count > 0) kept.Add(d with { DefendingPlayerOrPlaneswalker = legal[0] });
        }
        foreach (var c in must)
        {
            if (seen.Add(c)) kept.Add(new AgentAttack(c, BestFreeDefender(c, defenders, effects, restrictions).Defender!));
        }
        if (kept.Count == 1 && HasMarker(kept[0].Attacker, CantAttackAloneKeyword))
        {
            var lone = kept[0].Attacker;
            var companion = must.Contains(lone) ? Companion(lone, eligible, defenders, effects, restrictions) : null;
            if (companion != null) kept.Add(companion);
            else kept.Clear();
        }
        return new CombatPlan(kept);
    }

    // ------------------------------------------------------------------
    // Blocks
    // ------------------------------------------------------------------

    /// <summary>CR 509.1a — the creatures <paramref name="defender"/> can block
    /// with, as the game is now: untapped creatures they control that no effect
    /// says can't block. Read as the declare blockers step begins
    /// (<see cref="CombatFlow"/>), never earlier: a creature can arrive, leave,
    /// tap, untap or stop being a creature in the declare attackers step.</summary>
    public static IReadOnlyList<Permanent> EligibleBlockers(Player defender, ContinuousEffectsService? effects)
    {
        var eligible = defender.Zones.Battlefield.GetCards()
            .OfType<Permanent>()
            .Where(c => c.IsEffectivelyCreature() && !c.IsBattle && !c.IsTapped && !CombatAbilities.HasCantBlock(c))
            .ToList();
        var answers = DeclarationAnswers.ForOneOffer();
        var kept = 0;
        for (var i = 0; i < eligible.Count; i++)
        {
            var creature = eligible[i];
            var fx = effects ?? creature.ActiveEffects;
            if (fx is null || !fx.HasRestriction(creature, CombatRestriction.CannotBlock, ref answers))
                eligible[kept++] = creature;
        }

        eligible.RemoveRange(kept, eligible.Count - kept);
        return eligible;
    }

    /// <summary>CR 509.1a / 509.1b — for each creature in
    /// <paramref name="eligibleBlockers"/>, the attackers it may block (every
    /// restriction between the two obeyed). A blocker with no legal attacker
    /// is absent. Restrictions on the whole declaration (minimum blockers,
    /// "can't block alone") are not reflected here.</summary>
    public static IReadOnlyDictionary<Permanent, IReadOnlyList<Permanent>> LegalBlocks(
        IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> eligibleBlockers, ContinuousEffectsService? effects)
    {
        var result = new Dictionary<Permanent, IReadOnlyList<Permanent>>(ReferenceEqualityComparer.Instance);
        // Whether each attacker can't be blocked at all, asked once, not once for each blocker.
        var unblockable = new bool?[attackers.Count];
        var answers = DeclarationAnswers.ForOneOffer();
        foreach (var b in eligibleBlockers.Distinct(ReferenceEqualityComparer.Instance).Cast<Permanent>())
        {
            var fx = effects ?? b.ActiveEffects;
            if (BlockLegality.BlockerRefusal(b, fx, ref answers) is not null) continue;
            var legal = new List<Permanent>();
            for (var a = 0; a < attackers.Count; a++)
                if (BlockLegality.OfferedPair(b, attackers[a], effects, ref unblockable[a], ref answers)) legal.Add(attackers[a]);
            if (legal.Count > 0) result[b] = legal;
        }
        return result;
    }

    /// <summary>CR 509.1b — the fewest creatures that may block
    /// <paramref name="attacker"/>: 2 for menace, N for "can't be blocked
    /// except by N or more creatures", else 1.</summary>
    public static int MinBlockers(Permanent attacker)
    {
        var n = CombatAbilities.HasMenace(attacker) ? 2 : 1;
        return Math.Max(n, CombatAbilities.GetMinBlockerRestriction(attacker) ?? 1);
    }

    /// <summary>CR 509.1c — the largest number of requirements obeyed by free, legal blocks: exact, however many
    /// attackers need several blockers (<see cref="BlockSearch"/>).</summary>
    public static int MaxBlockRequirements(
        IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> eligibleBlockers, ContinuousEffectsService? effects,
        Func<Permanent, Permanent, bool>? taxed = null) =>
        new BlockBoard(attackers, eligibleBlockers, effects, taxed).Maximum;

    internal static int CountedMaxBlockRequirements(
        IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> eligibleBlockers, BlockSearchWork work) =>
        new BlockBoard(attackers, eligibleBlockers, null, null, work).Maximum;

    /// <summary>CR 509.1b–c — why the declaration is illegal, or null.</summary>
    public static string? ValidateBlocks(
        BlockPlan plan, IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> eligibleBlockers,
        ContinuousEffectsService? effects, Func<Permanent, Permanent, bool>? taxed = null) =>
        new BlockBoard(attackers, eligibleBlockers, effects, taxed).Check(plan);

    /// <summary>CR 509.1b–c — repair a declaration, retaining preferred legal pairs in order.</summary>
    public static BlockPlan RepairBlocks(
        BlockPlan plan, IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> eligibleBlockers,
        ContinuousEffectsService? effects, Func<Permanent, Permanent, bool>? taxed = null) =>
        new BlockBoard(attackers, eligibleBlockers, effects, taxed).Repair(plan);

    /// <summary>#3794 — count work on large boards without a clock.</summary>
    internal sealed class BlockSearchWork
    {
        /// <summary>Relaxed matchings solved (<see cref="BlockSearch"/>).</summary>
        public long Matchings { get; set; }

        /// <summary>Pairs scanned and flow arcs examined.</summary>
        public long Steps { get; set; }

        /// <summary>Units of flow pushed, or pairs taken without a flow.</summary>
        public long Augmentations { get; set; }

        /// <summary>Legal declarations the search found on the way to the best one.</summary>
        public long Candidates { get; set; }

        /// <summary>The most nodes waiting at once.</summary>
        public int PeakPending { get; set; }

        /// <summary>The arcs of the largest flow graph, reverse arcs included.</summary>
        public int PeakArcs { get; set; }
    }

    /// <summary>Whether <paramref name="c"/> has the marker keyword, printed or granted.</summary>
    public static bool HasMarker(Permanent c, string keyword)
    {
        if (c.ActiveEffects != null) return c.ActiveEffects.Compute(c).Keywords.Contains(keyword);
        return c.Abilities.OfType<Majik.Core.Abilities.KeywordAbility>()
            .Any(k => string.Equals(k.Keyword, keyword, StringComparison.OrdinalIgnoreCase));
    }

    private static string Name(object o) => o switch
    {
        Player p => p.Name,
        ICard c => c.Name,
        _ => o.ToString() ?? "that",
    };
}
