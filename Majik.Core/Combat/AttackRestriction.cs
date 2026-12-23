using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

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

    /// <summary>CR 508.1d — whether <paramref name="attacker"/> attacks <paramref name="defender"/> only if a cost is
    /// paid, so that no requirement can demand it. A counted cost that is now {0} is still a cost (CR 118.5).</summary>
    public virtual bool AsksToPay(Permanent attacker, object defender) => CostToAttack(attacker, defender) > 0;

    /// <summary>CR 508.1h — the generic mana the whole declaration costs under this restriction.</summary>
    internal virtual int CostToAttack(IReadOnlyList<AttackerDeclaration> attackers)
    {
        var total = 0;
        for (var i = 0; i < attackers.Count; i++)
            total = checked(total + CostToAttack(attackers[i].Attacker, attackers[i].DefendingPlayerOrPlaneswalker));
        return total;
    }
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
/// The protected player is the present controller of the source (CR 109.5,
/// "you"), and the planeswalkers that player controls where the words say so.
/// The amount is read from the board as a declaration is judged, once for all of
/// its attackers (CR 508.1h), so a counted tax follows its count.
/// </summary>
public sealed class PayPerAttackerRestriction : AttackRestriction
{
    private readonly Player? _player;
    private readonly Permanent? _source;
    private readonly IAbility? _ability;
    private readonly ObjectFilter? _attackers;
    private readonly bool _protectsPlaneswalkers;
    private readonly Quantity _generic;

    private PayPerAttackerRestriction(Player? player, Permanent? source, IAbility? ability, ObjectFilter? attackers,
        bool protectsPlaneswalkers, Quantity generic)
    {
        _player = player;
        _source = source;
        _ability = ability;
        _attackers = attackers;
        _protectsPlaneswalkers = protectsPlaneswalkers;
        _generic = generic;
    }

    /// <summary>The permanent whose ability this is, or null.</summary>
    internal Permanent? Source => _source;

    /// <summary>The frame's values: which creatures, whether planeswalkers, and the amount.</summary>
    internal (ObjectFilter? Attackers, bool Planeswalkers, Quantity Generic) Terms =>
        (_attackers, _protectsPlaneswalkers, _generic);

    /// <summary>A flat tax on attacking <paramref name="protectedPlayer"/> that no permanent's ability made.</summary>
    public static PayPerAttackerRestriction FlatMana(Player protectedPlayer, ManaCost cost)
    {
        ArgumentNullException.ThrowIfNull(protectedPlayer);
        ArgumentNullException.ThrowIfNull(cost);
        return new(protectedPlayer, null, null, null, false, cost.TotalValue);
    }

    /// <summary>The tax of <paramref name="source"/>'s static ability, in force while it is on the battlefield and
    /// has <paramref name="ability"/> (CR 604.1, 611.3a, 613.1f).</summary>
    internal static PayPerAttackerRestriction Of(Permanent source, IAbility ability, ObjectFilter? attackers,
        bool protectsPlaneswalkers, Quantity generic) => new(null, source, ability, attackers, protectsPlaneswalkers, generic);

    // CR 109.5 — "you" is the controller now; null while the ability is not there.
    private Player? You => _source is null ? _player
        : _source.Zone == ZoneType.Battlefield && _source.HasAttachedAbility(_ability!) ? _source.Controller : null;

    public override bool Protects(object defender) => You is { } you && Protects(you, defender);

    // CR 310, 508.1b — a battle its protector guards is not that player or their planeswalker.
    // CR 711 — typed Permanent (not the Planeswalker subclass) so a creature-front transform DFC flipped to its
    // planeswalker back, which carries a transient loyalty body (IsEffectivePlaneswalker), is also protected.
    private bool Protects(Player you, object defender) => ReferenceEquals(defender, you)
        || _protectsPlaneswalkers && defender is Permanent walker && walker.IsEffectivePlaneswalker()
            && ReferenceEquals(walker.Controller, you);

    private bool Taxes(Player you, Permanent attacker, object defender) => Protects(you, defender)
        && (_attackers is null
            || LiveDefinition.Matches(_attackers, new LiveScope(_source!, you, _source!.ActiveEffects), attacker));

    private int Amount => Math.Max(0, _source is null ? _generic.Fixed!.Value : _generic.In(_source));

    public override int CostToAttack(Permanent attacker, object defender) =>
        You is { } you && Taxes(you, attacker, defender) ? Amount : 0;

    public override bool AsksToPay(Permanent attacker, object defender) =>
        You is { } you && Taxes(you, attacker, defender);

    internal override int CostToAttack(IReadOnlyList<AttackerDeclaration> attackers)
    {
        if (You is not { } you) return 0;
        var taxed = 0;
        for (var i = 0; i < attackers.Count; i++)
            if (Taxes(you, attackers[i].Attacker, attackers[i].DefendingPlayerOrPlaneswalker)) taxed++;
        return taxed == 0 ? 0 : checked(taxed * Amount);
    }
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

    /// <summary>CR 508.1d — whether any cost in force must be paid, {0} included, for <paramref name="attacker"/> to
    /// attack <paramref name="defender"/>.</summary>
    internal bool AsksToPay(Permanent attacker, object defender)
    {
        foreach (var (restriction, source) in _entries)
            if (!StandingSource.IsLost(source) && restriction.AsksToPay(attacker, defender)) return true;
        return false;
    }

    /// <summary>CR 508.1h — the total generic mana a declaration costs, from every cost in force: each tax adds up.</summary>
    internal int CostToAttack(IReadOnlyList<AttackerDeclaration> attackers)
    {
        var total = 0;
        foreach (var (restriction, source) in _entries)
            if (!StandingSource.IsLost(source)) total = checked(total + restriction.CostToAttack(attackers));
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
