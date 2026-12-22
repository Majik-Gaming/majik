using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Core.Combat;

/// <summary>
/// CR 508.1g, 802.3a — a cost on attacking one
/// player, planeswalker or battle, such as Ghostly Prison's "Creatures can't
/// attack you unless their controller pays {2} for each creature attacking
/// you" (<see cref="PayPerAttackerRestriction"/>). It is asked about one
/// attacker and what that attacker would attack, so with several players it
/// touches only the attackers declared against the one it names. Registered
/// with the game's <see cref="AttackRestrictionRegistry"/>, which
/// <see cref="AttackRequest"/> reads for the total cost of a declaration (CR 508.1h), paid once.
/// </summary>
public abstract class AttackRestriction
{
    /// <summary>Player or planeswalker this restriction protects.</summary>
    public abstract bool Protects(object defender);

    /// <summary>The generic mana <paramref name="attacker"/> costs to attack
    /// <paramref name="defender"/>; 0 when this asks nothing.</summary>
    public virtual int CostToAttack(Permanent attacker, object defender) => 0;
}

/// <summary>
/// CR 508.1d, 802.3a — one requirement about whom a creature attacks ("attacks
/// that player each combat if able"; goad's "attacks a player other than you if
/// able", CR 701.15b). A legal declaration obeys as many requirements as the
/// restrictions allow, counting this one for each creature it is obeyed by. The
/// plain "attacks each combat if able" is the creature's own marker
/// (<see cref="CombatAbilities.MustAttackEachCombat"/>).
/// </summary>
/// <param name="obeyedBy">Whether that creature attacking that defender obeys
/// this requirement; false for every defender of a creature it does not apply
/// to.</param>
public sealed class AttackRequirement(Func<Permanent, object, bool> obeyedBy)
{
    public bool ObeyedBy(Permanent attacker, object defender) => obeyedBy(attacker, defender);
}

/// <summary>
/// Pay-N-per-attacker (CR 508.1g): "Creatures can't attack [you / you or
/// planeswalkers you control] unless their controller pays {cost} for each
/// creature [attacking that defender]."
///
/// The protected defender is the controlling player; optionally the
/// planeswalkers that player controls are also protected (Sphere of Safety —
/// "you or planeswalkers you control"). The cost is a
/// <see cref="Func{ManaCost}"/> evaluated when a declaration is judged, so a
/// dynamic tax (Sphere of Safety: {X} where X is the number of enchantments
/// the protected player controls) recomputes against the current board, while
/// a flat tax (Ghostly Prison / Propaganda: {2}) is just a constant.
/// </summary>
public sealed class PayPerAttackerRestriction : AttackRestriction
{
    private readonly Player _protectedPlayer;
    private readonly Func<ManaCost> _costPerAttacker;
    private readonly bool _protectsPlaneswalkers;
    private readonly Func<bool>? _isActive;

    private PayPerAttackerRestriction(
        Player protectedPlayer,
        Func<ManaCost> costPerAttacker,
        bool protectsPlaneswalkers,
        Func<bool>? isActive = null)
    {
        _protectedPlayer = protectedPlayer ?? throw new ArgumentNullException(nameof(protectedPlayer));
        _costPerAttacker = costPerAttacker ?? throw new ArgumentNullException(nameof(costPerAttacker));
        _protectsPlaneswalkers = protectsPlaneswalkers;
        _isActive = isActive;
    }

    /// <summary>The protected player.</summary>
    public Player ProtectedPlayer => _protectedPlayer;

    /// <summary>True when this restriction also protects the planeswalkers the
    /// protected player controls (Sphere of Safety).</summary>
    public bool ProtectsPlaneswalkers => _protectsPlaneswalkers;

    /// <summary>Ghostly Prison / Propaganda — flat {cost} per attacker on the
    /// protected player only. <paramref name="isActive"/>, when supplied, gates
    /// the paywall on the source enchantment still being on the battlefield, so
    /// the restriction auto-deactivates when the enchantment leaves (no LTB
    /// unregister needed — mirrors Static Prison's zone-guarded replacement).</summary>
    public static PayPerAttackerRestriction FlatMana(
        Player protectedPlayer, ManaCost cost, Func<bool>? isActive = null)
    {
        ArgumentNullException.ThrowIfNull(cost);
        return new PayPerAttackerRestriction(
            protectedPlayer, () => cost, protectsPlaneswalkers: false, isActive);
    }

    /// <summary>Sphere of Safety / Norn's Annex — dynamic per-attacker cost
    /// plus optional planeswalker protection. <paramref name="isActive"/> gates
    /// the paywall on the source still being on the battlefield (see
    /// <see cref="FlatMana"/>).</summary>
    public static PayPerAttackerRestriction Dynamic(
        Player protectedPlayer,
        Func<ManaCost> costPerAttacker,
        bool protectsPlaneswalkers = false,
        Func<bool>? isActive = null)
        => new(protectedPlayer, costPerAttacker, protectsPlaneswalkers, isActive);

    /// <summary>CR 508.1g — the cost the controller must pay for each attacker
    /// attacking the protected defender, evaluated now (so a dynamic tax sees
    /// the current board).</summary>
    public ManaCost CostPerAttacker => _costPerAttacker();

    /// <summary>True when the paywall is currently in force (the source
    /// enchantment is on the battlefield). Always true when no
    /// <c>isActive</c> gate was supplied.</summary>
    public bool IsActive => _isActive?.Invoke() ?? true;

    public override bool Protects(object defender)
    {
        if (!IsActive) return false;
        if (ReferenceEquals(defender, _protectedPlayer)) return true;
        // CR 711 — typed Permanent (not the Planeswalker subclass) so a
        // creature-front transform DFC flipped to its planeswalker back, which
        // carries a transient loyalty body (IsEffectivePlaneswalker) without
        // re-classing the runtime object, is also protected. Mirrors the
        // defender-side combat widening (Combat.TargetPlaneswalker /
        // CombatValidator.CanAttackPlaneswalker / DamageIntent.TargetPlaneswalker).
        if (_protectsPlaneswalkers && defender is Permanent pw && pw.IsEffectivePlaneswalker())
            return ReferenceEquals(pw.Controller, _protectedPlayer);
        return false;
    }

    public override int CostToAttack(Permanent attacker, object defender) =>
        Protects(defender) ? CostPerAttacker.TotalValue : 0;
}

/// <summary>CR 509.1d — a cost to block: "creatures can't block unless their
/// controller pays {cost} for each of those creatures".</summary>
public sealed class BlockCost
{
    private readonly Func<Permanent, Permanent, int>? _perPair;
    private readonly Func<Permanent, int>? _perBlocker;

    // Awesome Presence charges for blocking the enchanted attacker.
    public BlockCost(Func<Permanent, Permanent, int> genericFor) => _perPair = genericFor;

    private BlockCost(Func<Permanent, int> genericFor) => _perBlocker = genericFor;

    // Archangel of Tithes and War Cadence charge once for each creature declared.
    public static BlockCost PerBlocker(Func<Permanent, int> genericFor) => new(genericFor);

    internal bool IsPerBlocker => _perBlocker is not null;

    public int CostToBlock(Permanent blocker, Permanent attacker) =>
        _perBlocker?.Invoke(blocker) ?? _perPair!(blocker, attacker);
}

/// <summary>The restrictions, requirements and costs on attacking, and the costs
/// to block, in force in a game. CR 604.1, 613.1f: an entry made by a permanent's
/// own battlefield registration records that permanent
/// (<see cref="StandingSource"/>) and says nothing while it has lost its
/// abilities.</summary>
public sealed class AttackRestrictionRegistry
{
    private readonly List<(AttackRestriction Entry, Permanent? Source)> _entries = new();
    private readonly List<(AttackRequirement Entry, Permanent? Source)> _requirements = new();
    private readonly List<(BlockCost Entry, Permanent? Source)> _blockCosts = new();
    /// <summary>Every restriction registered, one of a lost ability included.</summary>
    public IReadOnlyList<AttackRestriction> Active => _entries.ConvertAll(e => e.Entry);
    public void Register(AttackRestriction r) => _entries.Add((r, StandingSource.Current));
    public void Unregister(AttackRestriction r) => Remove(_entries, r);
    public void Register(AttackRequirement r) => _requirements.Add((r, StandingSource.Current));
    public void Unregister(AttackRequirement r) => Remove(_requirements, r);

    private static bool Remove<T>(List<(T Entry, Permanent? Source)> list, T entry) where T : class
    {
        var index = list.FindIndex(e => ReferenceEquals(e.Entry, entry));
        if (index < 0) return false;
        list.RemoveAt(index);
        return true;
    }
    internal Action? RefreshRequirements { get; set; }

    /// <summary>#5824 — a copy of the game has the same restrictions,
    /// requirements and costs, over its own objects (CR 508.1c-h, 509.1d). What
    /// the game itself registers (<paramref name="wiring"/>: goad, CR 701.15)
    /// the copy makes for itself.</summary>
    internal void CarryInto(AttackRestrictionRegistry copy, Simulation.SimRebinder rebinder, IReadOnlySet<object>? wiring)
    {
        Permanent? Of(Permanent? source) => (Permanent?)rebinder.Rebind(source);
        foreach (var (restriction, source) in _entries) copy._entries.Add((rebinder.Bound(restriction), Of(source)));
        foreach (var (requirement, source) in _requirements)
            if (wiring?.Contains(requirement) != true) copy._requirements.Add((rebinder.Bound(requirement), Of(source)));
        foreach (var (cost, source) in _blockCosts) copy._blockCosts.Add((rebinder.Bound(cost), Of(source)));
        copy.BlockCostVersion += _blockCosts.Count;
    }

    internal int RequirementCount
    {
        get
        {
            RefreshRequirements?.Invoke();
            return _requirements.Count;
        }
    }
    internal int BlockCostVersion { get; private set; }

    internal bool HasBlockCosts => _blockCosts.Count > 0;

    public void Register(BlockCost cost)
    {
        _blockCosts.Add((cost, StandingSource.Current));
        BlockCostVersion++;
    }

    public void Unregister(BlockCost cost)
    {
        if (Remove(_blockCosts, cost)) BlockCostVersion++;
    }

    /// <summary>CR 508.1g — the generic mana <paramref name="attacker"/> costs
    /// to attack <paramref name="defender"/>, from every cost in force.</summary>
    public int CostToAttack(Permanent attacker, object defender)
    {
        var total = 0;
        foreach (var (restriction, source) in _entries)
            if (!StandingSource.IsLost(source)) total = checked(total + restriction.CostToAttack(attacker, defender));
        return total;
    }

    /// <summary>CR 508.1d — how many of the requirements registered here
    /// <paramref name="attacker"/> obeys by attacking
    /// <paramref name="defender"/>.</summary>
    public int RequirementsObeyed(Permanent attacker, object defender)
    {
        RefreshRequirements?.Invoke();
        return _requirements.Count(r => !StandingSource.IsLost(r.Source) && r.Entry.ObeyedBy(attacker, defender));
    }

    /// <summary>CR 509.1d — the generic mana <paramref name="blocker"/> costs
    /// to block <paramref name="attacker"/>, from every cost in force.</summary>
    public int CostToBlock(Permanent blocker, Permanent attacker)
    {
        // A cached block request asks this for every pair on each read (BlockBoard.TaxesMatch): no allocation.
        var total = 0;
        foreach (var (cost, source) in _blockCosts)
            if (!StandingSource.IsLost(source)) total = checked(total + cost.CostToBlock(blocker, attacker));
        return total;
    }

    // CR 509.1d — a blocker-wide cost is incurred at that blocker's first pair.
    // At the same pair, drop a pair-specific charge before dropping the whole blocker.
    internal IEnumerable<(BlockerDeclaration Block, bool PerBlocker, int Generic)> BlockCharges(
        IReadOnlyList<BlockerDeclaration> blocks)
    {
        if (!HasBlockCosts) yield break;
        var seen = new HashSet<Permanent>(ReferenceEqualityComparer.Instance);
        foreach (var block in blocks)
        {
            var first = seen.Add(block.Blocker);
            int wide = 0, pair = 0;
            foreach (var (cost, source) in _blockCosts)
            {
                if (StandingSource.IsLost(source)) continue;
                if (!cost.IsPerBlocker) pair += cost.CostToBlock(block.Blocker, block.Attacker);
                else if (first) wide += cost.CostToBlock(block.Blocker, block.Attacker);
            }
            if (wide > 0) yield return (block, true, wide);
            if (pair > 0) yield return (block, false, pair);
        }
    }

    internal bool IsTaxed(Permanent blocker, Permanent attacker) =>
        CostToBlock(blocker, attacker) > 0;
}
