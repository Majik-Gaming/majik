using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat.Declarations;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Combat;

/// <summary>
/// CR 508.1b, 802.3 — what one attacking creature attacks: a defending player,
/// or a planeswalker or battle of theirs. Every attack has a defending player
/// (CR 508.5, 802.2a): the player attacked, the controller of the planeswalker
/// or the protector of the battle, as it was when the creature began attacking
/// it. Ids only, so it is the same value in a simulated copy of the game.
/// </summary>
/// <param name="DefendingPlayer">The id of the defending player of this attack.</param>
/// <param name="Permanent">The planeswalker or battle attacked; null when the
/// player is attacked.</param>
public readonly record struct AttackTarget(Guid DefendingPlayer, ObjectRef? Permanent, bool IsBattle = false)
{
    /// <summary>The player is what is attacked.</summary>
    public bool IsPlayer => Permanent is null;

    /// <summary>An attack on <paramref name="player"/>.</summary>
    public static AttackTarget Player(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return new AttackTarget(player.Id, null);
    }

    /// <summary>An attack on <paramref name="planeswalker"/>, whose controller
    /// is the defending player (CR 508.5).</summary>
    public static AttackTarget Planeswalker(Permanent planeswalker)
    {
        ArgumentNullException.ThrowIfNull(planeswalker);
        var controller = planeswalker.Controller
            ?? throw new ArgumentException($"{planeswalker.Name} has no controller, so nobody defends it.", nameof(planeswalker));
        return new AttackTarget(controller.Id, planeswalker.Ref);
    }

    /// <summary>An attack on <paramref name="battle"/>, whose protector
    /// <paramref name="protector"/> is the defending player (CR 508.5).</summary>
    public static AttackTarget Battle(Permanent battle, Player protector)
    {
        ArgumentNullException.ThrowIfNull(battle);
        ArgumentNullException.ThrowIfNull(protector);
        return new AttackTarget(protector.Id, battle.Ref, IsBattle: true);
    }

    /// <summary>The target a declaration names
    /// (<see cref="AttackerDeclaration.DefendingPlayerOrPlaneswalker"/>): a
    /// player or a permanent. Null for anything else.</summary>
    public static AttackTarget? From(object? playerOrPermanent) => playerOrPermanent switch
    {
        Player player => Player(player),
        Permanent { IsBattle: true } battle => Services.BattleProtection.Protector(battle) is { } protector
            ? Battle(battle, protector) : null,
        Permanent { Controller: not null } permanent => Planeswalker(permanent),
        _ => null,
    };
}

/// <summary>One creature that is attacking (CR 508.1k, 508.4).</summary>
/// <param name="Attacker">The attacking creature.</param>
/// <param name="Target">What it attacks.</param>
/// <param name="Declared">True when it was declared as an attacker (CR 508.1);
/// false when it was put onto the battlefield attacking, which is "attacking"
/// but never "attacked" (CR 508.4).</param>
public sealed record Attack(ObjectRef Attacker, AttackTarget Target, bool Declared)
{
    /// <summary>What it attacked as it was declared or put attacking. A reselection changes <see cref="Target"/> and
    /// never this: the creature still attacked what was declared (CR 508.7a).</summary>
    internal AttackTarget DeclaredTarget { get; init; } = Target;

    internal bool FirstDeclarationOfTurn { get; init; }
}

/// <summary>One creature blocking one attacking creature (CR 509.1g, 509.4).</summary>
/// <param name="Blocker">The blocking creature.</param>
/// <param name="Attacker">The creature it blocks. It may be gone: the blocker
/// stays a blocking creature (CR 509.1g).</param>
/// <param name="Declared">True when it was declared as a blocker (CR 509.1);
/// false when it was put onto the battlefield blocking, which is "blocking"
/// but never "blocked" (CR 509.4).</param>
public sealed record Block(ObjectRef Blocker, ObjectRef Attacker, bool Declared);

/// <summary>
/// CR 506 to 511 — one combat as data of the game
/// (<see cref="Majik.Core.Game.Game.Combat"/>; from the declaration to the end of
/// combat, also once every attacker has left): who the attacking player is, what each attacking creature
/// attacks, which creatures block which, which attackers are blocked, and what
/// attacked and blocked earlier in this combat. <see cref="CombatFlow"/>
/// writes it and everything else reads it.
///
/// <para><b>Shaped for any number of players.</b> An attack names its own
/// target and with it its own defending player (CR 802.2a, 802.3). Nothing
/// here is "the defender" of the combat: the defending players are every
/// opponent of the attacking player (<see cref="DefendingPlayers"/>, CR
/// 802.2), and the ones who declare blockers are those something attacks
/// (<see cref="AttackedPlayers"/>, CR 802.4).</para>
///
/// <para><b>Keyed by object.</b> Creatures and what they attack are named by
/// <see cref="ObjectRef"/>, never held. A permanent that leaves the
/// battlefield is another object when it returns (CR 400.7), so it is out of
/// combat without anything removing it (CR 506.4), and an attacked
/// planeswalker that leaves is no longer attacked (CR 506.4c). A face-down
/// creature turned face up is the same object and stays in combat (CR
/// 708.8). Every query answers for objects on the battlefield now; a record
/// of one that has gone answers nothing, except what it was attacking (CR
/// 508.5).</para>
///
/// <para>Ids and values only: a simulated copy of the game gets the same
/// record (<see cref="Majik.Core.Game.GameBuilder.BuildCopy"/>), which is how
/// a copy made in the middle of a combat is in that combat.</para>
/// </summary>
public sealed partial class CombatState
{
    internal enum DamageProgress { Starting, FirstStrike, BetweenStrikes, Regular, Dealt }

    private sealed record Data(
        ImmutableList<Attack> Attacks,
        ImmutableList<Block> Blocks,
        ImmutableHashSet<ObjectRef> Blocked,
        ImmutableDictionary<ObjectRef, Attack> EverAttacking,
        ImmutableHashSet<ObjectRef> EverBlocking,
        ImmutableHashSet<ObjectRef> DeclaredBlockers,
        ImmutableHashSet<ObjectRef> NewlyBlockedAttackers,
        bool BlockersDeclared,
        DamageProgress DamageStep,
        ImmutableHashSet<ObjectRef>? FirstStrikers = null)
    {
        public static readonly Data Empty = new(
            ImmutableList<Attack>.Empty,
            ImmutableList<Block>.Empty,
            ImmutableHashSet<ObjectRef>.Empty,
            ImmutableDictionary<ObjectRef, Attack>.Empty,
            ImmutableHashSet<ObjectRef>.Empty,
            ImmutableHashSet<ObjectRef>.Empty,
            ImmutableHashSet<ObjectRef>.Empty,
            BlockersDeclared: false,
            DamageProgress.Starting);
    }

    private readonly Majik.Core.Game.Game _game;

    /// <summary>No object: what the attackers of a planeswalker or battle that
    /// was removed from combat are attacking (CR 506.4c).</summary>
    private static readonly ObjectRef NothingAttacked = new(Guid.Empty, 0);

    // One immutable value, replaced whole: a reader off the game's flow (a
    // snapshot for a client) sees one consistent combat.
    private volatile Data _data = Data.Empty;

    private Data Current
    {
        set
        {
            _data = value;
            _game.Services.Effects.BumpGeneration();
        }
    }

    internal CombatState(Majik.Core.Game.Game game, Player attackingPlayer)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(attackingPlayer);
        _game = game;
        AttackingPlayerId = attackingPlayer.Id;
    }

    /// <summary>The same combat for <paramref name="game"/>, a simulated copy
    /// of the game <paramref name="source"/> belongs to: its cards and players
    /// have the source's ids, so the record needs no translation.</summary>
    internal CombatState(Majik.Core.Game.Game game, CombatState source)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(source);
        _game = game;
        AttackingPlayerId = source.AttackingPlayerId;
        _data = source._data;
    }

    // ------------------------------------------------------------------
    // The players
    // ------------------------------------------------------------------

    /// <summary>The game this combat is fought in.</summary>
    internal Majik.Core.Game.Game Game => _game;

    /// <summary>CR 506.2 — the id of the attacking player.</summary>
    public Guid AttackingPlayerId { get; }

    /// <summary>CR 506.2 — the attacking player.</summary>
    public Player AttackingPlayer => PlayerOf(AttackingPlayerId)
        ?? throw new InvalidOperationException("The attacking player is not seated in this game.");

    /// <summary>
    /// CR 802.2 — the defending players: every opponent of the attacking
    /// player still in the game, in turn order after the attacking player
    /// (APNAP order, CR 101.4). In a two-player game, the other player (CR
    /// 506.2).
    /// </summary>
    public IReadOnlyList<Player> DefendingPlayers =>
        PlayersAfterTheAttackingPlayer().Where(p => !p.HasLost).ToList();

    /// <summary>
    /// CR 802.4 — the defending players something attacks: each player who is
    /// attacked, controls an attacked planeswalker or protects an attacked
    /// battle. These declare blockers, in this order (APNAP).
    /// </summary>
    public IReadOnlyList<Player> AttackedPlayers
    {
        get
        {
            var attacked = LiveAttacks().Select(a => a.Record.Target.DefendingPlayer).ToHashSet();
            return PlayersAfterTheAttackingPlayer().Where(p => !p.HasLost && attacked.Contains(p.Id)).ToList();
        }
    }

    // ------------------------------------------------------------------
    // The record
    // ------------------------------------------------------------------

    /// <summary>The attacking creatures, in the order they were declared or
    /// arrived, each with what it attacks.</summary>
    public IReadOnlyList<Attack> Attacks => LiveAttacks().Select(a => a.Record).ToList();

    // The identities in the combat record, including any objects that have since left the battlefield.
    internal ImmutableList<Attack> AttackRecords => _data.Attacks;

    internal IReadOnlyList<TriggeringObject> DeclaredAttackerObjects()
    {
        var history = _data.EverAttacking;
        var objects = ImmutableArray.CreateBuilder<TriggeringObject>(history.Count);
        foreach (var card in AttackingPlayer.Zones.Battlefield.CardsView)
            if (card is Permanent permanent && history.TryGetValue(permanent.Ref, out var attack) && attack.Declared)
                objects.Add(new TriggeringObject(permanent, attack.Attacker));
        return objects.ToImmutable();
    }

    /// <summary>The blocks of the creatures that are blocking, in the order
    /// they were declared or arrived.</summary>
    public IReadOnlyList<Block> Blocks => LiveBlocks().Select(b => b.Record).ToList();

    internal ImmutableList<Block> BlockRecords => _data.Blocks;

    /// <summary>CR 509.1h — the attacking creatures that are blocked. One stays
    /// blocked when every creature blocking it has gone.</summary>
    public IReadOnlyList<ObjectRef> Blocked
    {
        get
        {
            var blocked = _data.Blocked;
            return LiveAttacks().Select(a => a.Record.Attacker).Where(blocked.Contains).ToList();
        }
    }

    /// <summary>Every creature that has been attacking in this combat, with
    /// what it attacked, also once it has left combat (CR 508.5).</summary>
    public IReadOnlyCollection<Attack> AttackedThisCombat => _data.EverAttacking.Values.ToList();

    /// <summary>CR 506.5, 508.4 — the only declared attacker in this combat.
    /// Declaration history survives removal from combat and excludes creatures put attacking.</summary>
    internal bool WasDeclaredAlone(Permanent creature)
    {
        var reference = creature.Ref;
        var found = false;
        foreach (var (_, attack) in _data.EverAttacking)
        {
            if (!attack.Declared) continue;
            if (found || attack.Attacker != reference) return false;
            found = true;
        }
        return found;
    }

    /// <summary>
    /// CR 508.6, 702.121a — the ids of <paramref name="you"/>'s opponents that
    /// a creature was declared attacking in this combat; none when
    /// <paramref name="you"/> is not the attacking player. A planeswalker or
    /// battle attacked is not its player attacked, and a creature put onto the
    /// battlefield attacking never attacked (CR 508.4). The attackers may have
    /// left combat or the battlefield, and an opponent may have left the game
    /// (CR 800.4i): the attack still happened.
    /// </summary>
    public IReadOnlyList<Guid> OpponentsAttackedBy(Player you)
    {
        ArgumentNullException.ThrowIfNull(you);
        var opponents = new List<Guid>();
        if (you.Id != AttackingPlayerId) return opponents;
        foreach (var (_, attack) in _data.EverAttacking)
        {
            if (attack.Declared && OpponentAttacked(attack.DeclaredTarget, you.Id) is { } opponent && !opponents.Contains(opponent))
                opponents.Add(opponent);
        }
        return opponents;
    }

    // CR 102.2-3, 508.6 — the opponent a declared attack was on; null for a teammate, a planeswalker or a battle.
    private Guid? OpponentAttacked(AttackTarget target, Guid attackingPlayer) =>
        target.IsPlayer && Game.AreOpponents(attackingPlayer, target.DefendingPlayer) ? target.DefendingPlayer : null;

    /// <summary>Every creature that has been blocking in this combat, also once
    /// it has left combat.</summary>
    public IReadOnlyCollection<ObjectRef> BlockedThisCombat => _data.EverBlocking;

    /// <summary>CR 509.1 — blockers have been declared this combat: from then
    /// on each attacking creature is blocked or unblocked (CR 509.1h).</summary>
    public bool BlockersDeclared => _data.BlockersDeclared;

    /// <summary>CR 510.2 — combat damage has been dealt this combat.</summary>
    public bool CombatDamageDealt => _data.DamageStep == DamageProgress.Dealt;

    internal DamageProgress DamageStep => _data.DamageStep;
    internal ImmutableHashSet<ObjectRef>? FirstStrikers => _data.FirstStrikers;

    // ------------------------------------------------------------------
    // Questions about one permanent
    // ------------------------------------------------------------------

    /// <summary>CR 508.1k, 508.4 — <paramref name="creature"/> is an attacking
    /// creature.</summary>
    public bool IsAttacking(Permanent? creature) => AttackOf(creature) is not null;

    /// <summary>CR 506.5 — the creature is attacking and no other creature is attacking.</summary>
    internal bool IsAttackingAlone(Permanent creature)
    {
        if (!IsAttacking(creature)) return false;
        return _data.Attacks.Count == 1 || !_data.Attacks.Any(attack =>
            attack.Attacker != creature.Ref && OnBattlefield(attack.Attacker) is not null);
    }

    /// <summary>CR 509.1g, 509.4 — the current attack assignments of a blocking creature.</summary>
    internal IEnumerable<ObjectRef> AttackerRefsBlockedBy(Permanent blocker) =>
        AttackersBlockedBy(blocker).Select(attacker => attacker.Ref);

    /// <summary>CR 509.1g, 608.2b — <paramref name="blocker"/> is blocking the object <paramref name="attacker"/>, or was
    /// when that attacker left the battlefield. One removed from combat (CR 506.4) is no longer blocked by anything.</summary>
    internal bool IsBlocking(Permanent blocker, ObjectRef attacker)
    {
        if (!blocker.IsPresentOnBattlefield) return false;
        var self = blocker.Ref;
        return _data.Blocks.Exists(block => block.Blocker == self && block.Attacker == attacker)
            && _data.Attacks.Exists(attack => attack.Attacker == attacker);
    }

    /// <summary>CR 509.1g, 509.4 — <paramref name="creature"/> is a blocking
    /// creature.</summary>
    public bool IsBlocking(Permanent? creature)
    {
        if (creature is null || !creature.IsPresentOnBattlefield) return false;
        var self = creature.Ref;
        foreach (var block in _data.Blocks)
        {
            if (block.Blocker == self) return true;
        }
        return false;
    }

    /// <summary><paramref name="creature"/> is attacking or blocking.</summary>
    public bool IsAttackingOrBlocking(Permanent? creature) => IsAttacking(creature) || IsBlocking(creature);

    /// <summary>CR 509.1h — <paramref name="creature"/> is a blocked creature:
    /// it is attacking and a creature was declared as a blocker for it, or put
    /// onto the battlefield blocking it. It stays blocked whatever happens to
    /// its blockers.</summary>
    public bool IsBlocked(Permanent? creature) =>
        AttackOf(creature) is { } attack && WasBlocked(attack.Attacker);

    internal bool WasBlocked(ObjectRef attacker) => _data.Blocked.Contains(attacker);

    /// <summary>CR 509.3a,c — membership in the most recent declaration, by object identity.</summary>
    internal bool BlockedOrBecameBlockedInDeclaration(ObjectRef creature)
    {
        return DeclaredAsBlocker(creature) || BecameBlockedInDeclaration(creature);
    }

    /// <summary>CR 509.3a — a creature of the most recent block declaration, by object identity.</summary>
    internal bool DeclaredAsBlocker(ObjectRef creature) => _data.DeclaredBlockers.Contains(creature);

    /// <summary>CR 509.3c — an attacker the most recent block declaration made a blocked creature.</summary>
    internal bool BecameBlockedInDeclaration(ObjectRef creature) => _data.NewlyBlockedAttackers.Contains(creature);

    /// <summary>CR 509.1h — <paramref name="creature"/> is an unblocked
    /// creature: it is attacking, blockers have been declared, and none was
    /// declared for it. One put onto the battlefield attacking after blockers
    /// were declared is unblocked (CR 508.4).</summary>
    public bool IsUnblocked(Permanent? creature)
    {
        var data = _data;
        return data.BlockersDeclared && AttackOf(creature) is { } attack && !data.Blocked.Contains(attack.Attacker);
    }

    /// <summary>The attack of <paramref name="creature"/>; null when it is not
    /// attacking.</summary>
    public Attack? AttackOf(Permanent? creature)
    {
        if (creature is null || !creature.IsPresentOnBattlefield) return null;
        return RecordedAttackOf(creature.Ref);
    }

    // Reselection may know a record's position from the batch that found it. A departure can move that position.
    internal Attack? AttackOf(Permanent creature, int attackIndex)
    {
        var attacks = _data.Attacks;
        if (!AttackAt(attacks, creature.Ref, attackIndex)) return AttackOf(creature);
        return creature.IsPresentOnBattlefield ? attacks[attackIndex] : null;
    }

    private static bool AttackAt(ImmutableList<Attack> attacks, ObjectRef attacker, int index) =>
        index >= 0 && index < attacks.Count && attacks[index].Attacker == attacker;

    private Attack? RecordedAttackOf(ObjectRef attacker)
    {
        foreach (var attack in _data.Attacks)
        {
            if (attack.Attacker == attacker) return attack;
        }
        return null;
    }

    /// <summary>
    /// CR 508.1b — the player, planeswalker or battle
    /// <paramref name="creature"/> is attacking. Null when it is not attacking,
    /// and when the planeswalker or battle it attacks has gone: it is still an
    /// attacking creature, attacking nothing (CR 506.4c).
    /// </summary>
    public object? DefenderOf(Permanent? creature) =>
        AttackOf(creature) is { } attack ? Resolve(attack.Target) : null;

    /// <summary>The target of an attack still recorded for this exact object. An object that
    /// left the battlefield keeps its prior record, while removal from combat clears it (CR 506.4, 608.2h).</summary>
    internal object? DefenderOfRecordedAttack(ObjectRef attacker) =>
        RecordedAttackOf(attacker) is { } attack ? Resolve(attack.Target) : null;

    /// <summary>CR 704.5x — an attacking creature is attacking <paramref name="permanent"/>.</summary>
    internal bool IsBeingAttacked(Permanent permanent) =>
        _data.Attacks.Any(a => a.Target.Permanent == permanent.Ref && OnBattlefield(a.Attacker) is not null
            && ReferenceEquals(Resolve(a.Target), permanent));

    /// <summary>
    /// CR 508.5, 802.2a — the defending player for <paramref name="creature"/>:
    /// the player it attacks, the controller of the planeswalker it attacks or
    /// the protector of the battle it attacks. For a creature no longer
    /// attacking, the one it was attacking before it left combat. Null when it
    /// has not been attacking in this combat.
    /// </summary>
    public Player? DefendingPlayerOf(Permanent? creature) =>
        creature is null ? null : DefendingPlayerOf(creature.Ref);

    // CR 702.19e preserves the defending seat when the attacked planeswalker leaves combat.
    internal Player? RemovedPlaneswalkerDefender(Permanent creature) =>
        _data.EverAttacking.TryGetValue(creature.Ref, out var attack)
        && attack.Target is { IsBattle: false, IsPlayer: false }
            ? PlayerOf(attack.Target.DefendingPlayer)
            : null;

    /// <inheritdoc cref="DefendingPlayerOf(Permanent?)"/>
    public Player? DefendingPlayerOf(ObjectRef creature) =>
        _data.EverAttacking.TryGetValue(creature, out var attack) ? PlayerOf(attack.Target.DefendingPlayer) : null;

    // ------------------------------------------------------------------
    // Lists
    // ------------------------------------------------------------------

    /// <summary>The attacking creatures, in the order they were declared or
    /// arrived.</summary>
    public IReadOnlyList<Permanent> AttackingCreatures() => LiveAttacks().Select(a => a.Creature).ToList();

    /// <summary>The creatures attacking <paramref name="defendingPlayer"/>, a
    /// planeswalker they control or a battle they protect (CR 802.4a).</summary>
    public IReadOnlyList<Permanent> AttackingCreatures(Player defendingPlayer)
    {
        ArgumentNullException.ThrowIfNull(defendingPlayer);
        return LiveAttacks()
            .Where(a => a.Record.Target.DefendingPlayer == defendingPlayer.Id)
            .Select(a => a.Creature)
            .ToList();
    }

    /// <summary>CR 506.4, 508.1b, 508.4. Count creatures attacking the player directly right now.</summary>
    internal int CountCreaturesAttackingPlayer(Player player)
    {
        var count = 0;
        foreach (var attack in _data.Attacks)
            if (attack.Target.IsPlayer && attack.Target.DefendingPlayer == player.Id
                && OnBattlefield(attack.Attacker) is { } creature && creature.IsEffectivelyCreature())
                count++;
        return count;
    }

    /// <summary>CR 508.4, 608.2h: one battlefield scan, regardless of controller or defender.</summary>
    internal int CountOtherAttackersSharingType(Permanent recipient)
    {
        var attacks = _data.Attacks;
        if (attacks.IsEmpty) return 0;
        var types = recipient.GetEffectiveSubtypes();
        if (!types.Any(Effects.CreatureTypes.IsCreatureType)) return 0;

        // An attack record holds only an object reference. Index the batch so resolving those references does not
        // search the battlefield separately for each attacker.
        var peers = new HashSet<ObjectRef>(attacks.Count);
        foreach (var attack in attacks)
            if (attack.Attacker != recipient.Ref) peers.Add(attack.Attacker);
        if (peers.Count == 0) return 0;

        var count = 0;
        foreach (var player in _game.Players)
        {
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Permanent peer || !peers.Remove(peer.Ref)) continue;
                if (peer.IsEffectivelyCreature() && Effects.CreatureTypes.Share(types, peer.GetEffectiveSubtypes())) count++;
                if (peers.Count == 0) return count;
            }
        }
        return count;
    }

    /// <summary>CR 508.6. The opponents of this ability's controller who are directly attacking the named player now.</summary>
    internal IReadOnlyList<object> OpponentsAttackingPlayer(Player controller, Player attacked)
    {
        List<object>? opponents = null;
        foreach (var attack in _data.Attacks)
        {
            if (!attack.Target.IsPlayer || attack.Target.DefendingPlayer != attacked.Id
                || OnBattlefield(attack.Attacker) is not { Controller: { IsInGame: true } attacker } creature
                || !Game.AreOpponents(controller.Id, attacker.Id) || !creature.IsEffectivelyCreature()) continue;
            opponents ??= [];
            if (!opponents.Contains(attacker)) opponents.Add(attacker);
        }
        return opponents is null ? [] : opponents;
    }

    /// <summary>The blocking creatures, each once, in the order they were
    /// declared or arrived.</summary>
    public IReadOnlyList<Permanent> BlockingCreatures()
    {
        var result = new List<Permanent>();
        foreach (var (_, blocker) in LiveBlocks())
        {
            if (!result.Any(b => ReferenceEquals(b, blocker))) result.Add(blocker);
        }
        return result;
    }

    /// <summary>The attacking creatures, then the blocking creatures.</summary>
    public IReadOnlyList<Permanent> AttackingOrBlocking()
    {
        var result = new List<Permanent>(AttackingCreatures());
        foreach (var blocker in BlockingCreatures())
        {
            if (!result.Any(c => ReferenceEquals(c, blocker))) result.Add(blocker);
        }
        return result;
    }

    /// <summary>The creatures blocking <paramref name="attacker"/> that are
    /// still in combat, in the order they were declared or arrived.</summary>
    public IReadOnlyList<Permanent> BlockersOf(Permanent attacker)
    {
        ArgumentNullException.ThrowIfNull(attacker);
        if (!IsAttacking(attacker)) return Array.Empty<Permanent>();
        var self = attacker.Ref;
        return LiveBlocks().Where(b => b.Record.Attacker == self).Select(b => b.Creature).ToList();
    }

    /// <summary>Every block between creatures that are still in combat, in the order they were declared or arrived: what
    /// <see cref="BlockersOf"/> says of each attacker, read once.</summary>
    internal List<Majik.Core.Players.Agents.BlockerDeclaration> LiveBlockPairs()
    {
        var attackers = new Dictionary<ObjectRef, Permanent>();
        foreach (var (attack, creature) in LiveAttacks()) attackers[attack.Attacker] = creature;
        var pairs = new List<Majik.Core.Players.Agents.BlockerDeclaration>();
        foreach (var (block, blocker) in LiveBlocks())
            if (attackers.TryGetValue(block.Attacker, out var attacker)) pairs.Add(new(blocker, attacker));
        return pairs;
    }

    /// <summary>CR 400.7, 506.4. Count an attacker's recorded blockers in one battlefield scan.</summary>
    internal int LiveBlockerCount(Permanent attacker)
    {
        if (!IsAttacking(attacker)) return 0;
        var self = attacker.Ref;
        HashSet<ObjectRef>? candidates = null;
        foreach (var block in _data.Blocks)
            if (block.Attacker == self) (candidates ??= []).Add(block.Blocker);
        if (candidates is null) return 0;

        var count = 0;
        foreach (var player in _game.Players)
        {
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Permanent { IsPresentOnBattlefield: true } blocker
                    || !candidates.Remove(blocker.Ref)) continue;
                count++;
                if (candidates.Count == 0) return count;
            }
        }
        return count;
    }

    /// <summary>The attacking creatures <paramref name="blocker"/> is blocking
    /// that are still in combat, in attack order.</summary>
    public IReadOnlyList<Permanent> AttackersBlockedBy(Permanent blocker)
    {
        ArgumentNullException.ThrowIfNull(blocker);
        if (!blocker.IsPresentOnBattlefield) return Array.Empty<Permanent>();
        var self = blocker.Ref;
        var blocked = _data.Blocks.Where(b => b.Blocker == self).Select(b => b.Attacker).ToHashSet();
        if (blocked.Count == 0) return Array.Empty<Permanent>();
        return LiveAttacks().Where(a => blocked.Contains(a.Record.Attacker)).Select(a => a.Creature).ToList();
    }

    // ------------------------------------------------------------------
    // Changes: the combat flow's, and the effects that say "attacking",
    // "blocking" or "remove from combat"
    // ------------------------------------------------------------------

    /// <summary>CR 508.1k — each declared creature becomes an attacking
    /// creature, all of them before anything triggers on the attack.</summary>
    internal void DeclareAttackers(IEnumerable<Majik.Core.Players.Agents.AttackerDeclaration> declared)
    {
        ArgumentNullException.ThrowIfNull(declared);
        foreach (var attack in declared)
        {
            var target = AttackTarget.From(attack.DefendingPlayerOrPlaneswalker)
                ?? throw new ArgumentException(
                    $"{attack.Attacker.Name} is declared attacking something that is neither a player nor a permanent (CR 506.3).",
                    nameof(declared));
            if (!AddAttack(attack.Attacker, target, declared: true)) continue;
            attack.Attacker.NoteAttackedOnTurn(Game.TurnNumber);
            Game.Services.TurnState.RecordAttackerDeclared(AttackingPlayerId, attack.Attacker.Ref,
                OpponentAttacked(target, AttackingPlayerId));
        }
    }

    /// <summary>Each creature declared attacking a player this combat, with that player (CR 508.1b, 508.4), also
    /// once it has left combat.</summary>
    internal ImmutableArray<(ObjectRef Creature, Guid Attacked)> DeclaredAttacksOnPlayers()
    {
        var history = _data.EverAttacking;
        if (history.IsEmpty) return [];
        var attacks = ImmutableArray.CreateBuilder<(ObjectRef, Guid)>(history.Count);
        foreach (var (creature, attack) in history)
            if (DeclaredAtPlayer(attack)) attacks.Add((creature, attack.DeclaredTarget.DefendingPlayer));
        return attacks.ToImmutable();
    }

    internal HashSet<Guid> DeclaredPlayerTargets()
    {
        var targets = new HashSet<Guid>();
        foreach (var (_, attack) in _data.EverAttacking)
            if (DeclaredAtPlayer(attack)) targets.Add(attack.DeclaredTarget.DefendingPlayer);
        return targets;
    }

    private static bool DeclaredAtPlayer(Attack attack) => attack is { Declared: true, DeclaredTarget.IsPlayer: true };

    /// <summary>Build the declaration event payload without changing combat or turn history (CR 508.1m).</summary>
    public static IReadOnlyList<Events.GameEvent> PreviewDeclaration(Player attacker, CombatPlan plan)
    {
        if (plan.Attackers.Count == 0) return [];
        var game = attacker.Game ?? throw new ArgumentException("A declaration needs a game.", nameof(attacker));
        var combat = new CombatState(game, attacker);
        foreach (var declaration in plan.Attackers)
            if (AttackTarget.From(declaration.DefendingPlayerOrPlaneswalker) is { } target)
                combat.AddAttack(declaration.Attacker, target, declared: true, preview: true);
        var power = plan.Attackers.Sum(declaration => (long)declaration.Attacker.GetEffectivePower());
        var declared = new AttackersDeclaredEvent(combat, game.HasGoadedAttacker(combat, plan.Attackers), plan.Attackers);
        var targetCounts = AttackDeclaring.CountDirectAttacks(plan.Attackers);
        var individuals = plan.Attackers.Select(declaration => new CreatureAttacksEvent(declaration.Attacker,
                declaration.DefendingPlayerOrPlaneswalker)
                {
                    FirstDeclarationOfTurn = combat.FirstDeclarationOfTurn(declaration.Attacker.Ref),
                    DeclaredCount = plan.Attackers.Count,
                    DirectDeclaredCount = targetCounts.Against(declaration.DefendingPlayerOrPlaneswalker),
                    DeclaredPowerTotal = power,
                });
        if (!game.Services.Triggers.WatchesAttackedTargets) return [.. individuals, declared];
        return [.. individuals, declared, .. AttackedTargetEvent.Of(declared, plan.Attackers)];
    }

    /// <summary>CR 508.4 — <paramref name="creature"/>, just put onto the
    /// battlefield attacking, is attacking <paramref name="target"/>. It was
    /// never declared.</summary>
    internal void PutAttacking(Permanent creature, AttackTarget target) =>
        AddAttack(creature, target, declared: false);

    /// <summary>
    /// CR 508.7 — the attacking creature <paramref name="attacker"/> attacks <paramref name="target"/> from now on.
    /// Not a new attack: it is not removed from combat, nothing triggers on attacking, its tapped state and blocks
    /// stay, and it still attacked what was declared (CR 508.7a). No requirement, restriction or cost of the
    /// declaration applies (CR 508.7b): the caller offers the targets of CR 508.7c. False when it is not attacking or
    /// already attacks that.
    /// </summary>
    internal bool Reselect(ObjectRef attacker, AttackTarget target) =>
        OnBattlefield(attacker) is { } creature && Reselect(creature, target, -1);

    internal bool Reselect(Permanent creature, AttackTarget target, int attackIndex)
    {
        if (!creature.IsPresentOnBattlefield) return false;
        var attacker = creature.Ref;
        var data = _data;
        var at = AttackAt(data.Attacks, attacker, attackIndex)
            ? attackIndex : data.Attacks.FindIndex(a => a.Attacker == attacker);
        if (at < 0 || data.Attacks[at].Target == target) return false;
        Current = data with
        {
            Attacks = data.Attacks.SetItem(at, data.Attacks[at] with { Target = target }),
            EverAttacking = data.EverAttacking.SetItem(attacker, data.EverAttacking[attacker] with { Target = target }),
        };
        return true;
    }

    /// <summary>What <paramref name="attacker"/> attacks now, when a reselection moved it off what was declared; null
    /// when it attacks what was declared. <c>Attacked</c> is null when that permanent has gone.</summary>
    internal (Player? DefendingPlayer, object? Attacked)? ChangedTargetOf(ObjectRef attacker) =>
        _data.EverAttacking.TryGetValue(attacker, out var attack) && attack.Target != attack.DeclaredTarget
            ? (PlayerOf(attack.Target.DefendingPlayer), Resolve(attack.Target)) : null;

    internal bool FirstDeclarationOfTurn(ObjectRef attacker) =>
        _data.EverAttacking.TryGetValue(attacker, out var attack) && attack.FirstDeclarationOfTurn;

    private bool AddAttack(Permanent creature, AttackTarget target, bool declared, bool preview = false)
    {
        ArgumentNullException.ThrowIfNull(creature);
        var data = _data;
        var self = creature.Ref;
        // Fresh entrants have never attacked, so a batch does not rescan the growing attack list.
        if (data.EverAttacking.ContainsKey(self) && data.Attacks.Any(a => a.Attacker == self)) return false;
        var attack = new Attack(self, target, declared)
        {
            FirstDeclarationOfTurn = declared && !creature.AttackedOnTurn(Game.TurnNumber),
        };
        var updated = data with
        {
            Attacks = data.Attacks.Add(attack),
            EverAttacking = data.EverAttacking.SetItem(self, attack),
        };
        if (preview) _data = updated;
        else Current = updated;
        return true;
    }

    /// <summary>CR 509.1g, 509.1h — each declared creature becomes a blocking
    /// creature and its attacker a blocked one; the declaration is complete, so
    /// every other attacking creature is unblocked.</summary>
    internal void DeclareBlockers(IEnumerable<Majik.Core.Players.Agents.BlockerDeclaration> declared)
    {
        ArgumentNullException.ThrowIfNull(declared);
        var added = new List<(Permanent Blocker, Permanent Attacker)>();
        // With no earlier blocks, the combat's own sets are exactly the declaration.
        var blockers = _data.EverBlocking.IsEmpty ? null : ImmutableHashSet.CreateBuilder<ObjectRef>();
        var newlyBlocked = _data.Blocked.IsEmpty ? null : ImmutableHashSet.CreateBuilder<ObjectRef>();
        foreach (var block in declared)
        {
            if (AddBlock(block.Blocker, block.Attacker, declared: true, out _))
            {
                added.Add((block.Blocker, block.Attacker));
                blockers?.Add(block.Blocker.Ref);
                // CR 509.3c — a declared blocker counts whatever was put blocking before the
                // declaration: no attacker was an unblocked creature then (CR 509.1h).
                newlyBlocked?.Add(block.Attacker.Ref);
            }
        }
        Current = _data with
        {
            BlockersDeclared = true,
            DeclaredBlockers = blockers?.ToImmutable() ?? _data.EverBlocking,
            NewlyBlockedAttackers = newlyBlocked?.ToImmutable() ?? _data.Blocked,
        };
        WatchBlockDeclaration(added);
        foreach (var (blocker, attacker) in added)
            Game.Services.Triggers.EvaluateTriggers(new AttackerBlockedByCreature(attacker, blocker, putBlocking: false));
    }

    /// <summary>CR 509.4 — <paramref name="blocker"/>, just put onto the
    /// battlefield blocking, is blocking <paramref name="attacker"/>, which is
    /// a blocked creature from now on (CR 509.1h). It was never declared.</summary>
    internal void PutBlocking(Permanent blocker, Permanent attacker)
    {
        if (!AddBlock(blocker, attacker, declared: false, out var becameBlocked)) return;
        var triggers = Game.Services.Triggers;
        WatchPutBlocking(attacker, blocker, becameBlocked);
        triggers.EvaluateTriggers(new AttackerBlockedByCreature(attacker, blocker, putBlocking: true));
        if (becameBlocked && _data.BlockersDeclared)
            triggers.EvaluateTriggers(new AttackerBecameBlockedEvent(attacker.Ref));
    }

    private bool AddBlock(Permanent blocker, Permanent attacker, bool declared, out bool becameBlocked)
    {
        ArgumentNullException.ThrowIfNull(blocker);
        ArgumentNullException.ThrowIfNull(attacker);
        var data = _data;
        var block = new Block(blocker.Ref, attacker.Ref, declared);
        var blocked = data.Blocked.Add(block.Attacker);
        becameBlocked = !ReferenceEquals(data.Blocked, blocked);
        if (data.Blocks.Any(b => b.Blocker == block.Blocker && b.Attacker == block.Attacker)) return false;
        Current = data with
        {
            Blocks = data.Blocks.Add(block),
            Blocked = blocked,
            EverBlocking = data.EverBlocking.Add(block.Blocker),
        };
        return true;
    }

    // CR 510.4 — copies keep the current step and the original first-strike roster.
    internal void StartFirstStrike(ImmutableHashSet<ObjectRef> creatures) =>
        _data = _data with { DamageStep = DamageProgress.FirstStrike, FirstStrikers = creatures };

    internal void StartRegularDamage() => _data = _data with { DamageStep = DamageProgress.Regular };

    /// <summary>
    /// CR 510.2, 510.4 — the damage of the step under way is dealt: the first strike step's, or this combat's last.
    /// Said as the damage is committed, so a copy made at a question about its results (the order of two rules about
    /// a lifelink gain) does not deal it again, and once more by the step itself, which may have had none to deal.
    /// The second time changes nothing.
    /// </summary>
    internal void MarkDamageStepDealt()
    {
        // No continuous effect reads the damage step, so nothing they made needs working out again.
        if (_data.DamageStep == DamageProgress.FirstStrike)
            _data = _data with { DamageStep = DamageProgress.BetweenStrikes };
        else if (_data.DamageStep is DamageProgress.Starting or DamageProgress.Regular)
            _data = _data with { DamageStep = DamageProgress.Dealt };
    }

    /// <summary>
    /// CR 506.4 — remove <paramref name="permanent"/> from combat, for an
    /// effect that says so, a creature that regenerates (CR 701.19c) or a
    /// permanent whose controller changed (one that stops being a creature is
    /// found by <see cref="ReconcileCombatants"/>): it stops being an attacking,
    /// blocking, blocked and unblocked creature, and the rest of the combat
    /// goes on. An attacker it was blocking stays blocked (CR 509.1h). A
    /// planeswalker or battle that was attacked is no longer attacked: its
    /// attackers go on attacking nothing (CR 506.4c). A permanent that leaves
    /// the battlefield needs no call: it is no longer the object recorded here.
    /// </summary>
    public void RemoveFromCombat(Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        var self = permanent.Ref;
        var data = Without(_data, self);
        var index = 0;
        foreach (var attack in data.Attacks)
        {
            if (attack.Target.Permanent == self) data = WithoutDefenderAt(data, index, attack);
            index++;
        }
        Current = data;
    }

    // ------------------------------------------------------------------
    // Resolution: a record names an object; the object is found on the
    // battlefield or it is gone.
    // ------------------------------------------------------------------

    /// <summary>
    /// CR 506.4 — what stopped being what combat needs of it leaves the combat: an attacking or
    /// blocking permanent that is not a creature (or is a battle), and an attacked permanent that
    /// is no longer the planeswalker or battle it was (CR 506.4c). The record is removed, so it
    /// does not come back when the type does. Each role is judged by itself (CR 506.4d, 506.4e).
    /// Asked when permanents enter or leave the battlefield, which is at once (a blink within one
    /// resolution counts), and before each pass of state-based actions, for a type changed by
    /// anything else. Nothing is allocated when nothing has changed.
    /// </summary>
    internal void ReconcileCombatants()
    {
        // Each loop reads the list as it was: a removal replaces _data and leaves this one alone.
        var attacks = _data.Attacks;
        for (var i = 0; i < attacks.Count; i++)
        {
            if (NoLongerACombatant(attacks[i].Attacker)) Current = Without(_data, attacks[i].Attacker);
        }

        var blocks = _data.Blocks;
        for (var i = 0; i < blocks.Count; i++)
        {
            if (NoLongerACombatant(blocks[i].Blocker)) Current = Without(_data, blocks[i].Blocker);
        }

        attacks = _data.Attacks;
        for (var i = 0; i < attacks.Count; i++)
        {
            var target = attacks[i].Target;
            if (target.Permanent is not { } reference || reference == NothingAttacked) continue;
            // A planeswalker that left is another object, which Resolve already answers with nothing.
            var gone = target.IsBattle
                ? Resolve(target) is null
                : OnBattlefield(reference) is { } walker && !CurrentCharacteristics.HasType(walker, CardType.Planeswalker);
            if (gone) Current = _data with { Attacks = _data.Attacks.SetItem(i, Unattacking(attacks[i])) };
        }
    }

    private bool NoLongerACombatant(ObjectRef reference) =>
        OnBattlefield(reference) is { } permanent && (!permanent.IsEffectivelyCreature() || permanent.IsBattle);

    /// <summary><paramref name="data"/> in which <paramref name="creature"/> is no longer an
    /// attacking, blocking, blocked or unblocked creature.</summary>
    private static Data Without(Data data, ObjectRef creature) => data with
    {
        Attacks = data.Attacks.RemoveAll(a => a.Attacker == creature),
        Blocks = data.Blocks.RemoveAll(b => b.Blocker == creature),
        Blocked = data.Blocked.Remove(creature),
    };

    private static Attack Unattacking(Attack attack) =>
        attack with { Target = attack.Target with { Permanent = NothingAttacked } };

    private static Data WithoutDefenderAt(Data data, int index, Attack attack)
    {
        var changed = Unattacking(attack);
        // CR 506.4c, 508.5. A pending attack trigger reads the same missing defender as combat damage.
        return data with
        {
            Attacks = data.Attacks.SetItem(index, changed),
            EverAttacking = data.EverAttacking.SetItem(attack.Attacker, changed),
        };
    }

    private List<(Attack Record, Permanent Creature)> LiveAttacks()
    {
        var attacks = _data.Attacks;
        var result = new List<(Attack, Permanent)>(attacks.Count);
        foreach (var attack in attacks)
        {
            if (OnBattlefield(attack.Attacker) is { } creature) result.Add((attack, creature));
        }
        return result;
    }

    private List<(Block Record, Permanent Creature)> LiveBlocks()
    {
        var blocks = _data.Blocks;
        var result = new List<(Block, Permanent)>(blocks.Count);
        foreach (var block in blocks)
        {
            if (OnBattlefield(block.Blocker) is { } creature) result.Add((block, creature));
        }
        return result;
    }

    internal object? Resolve(AttackTarget target)
    {
        if (target.Permanent is not { } reference) return PlayerOf(target.DefendingPlayer);
        if (OnBattlefield(reference) is not { } permanent) return null;
        if (!target.IsBattle) return permanent;
        // CR 506.4e. A battle that is still a planeswalker can stay under attack
        // if the planeswalker's controller is the seat defending it.
        return permanent.IsBattle || (permanent.IsEffectivePlaneswalker()
            && permanent.Controller?.Id == target.DefendingPlayer) ? permanent : null;
    }

    private Permanent? OnBattlefield(ObjectRef reference)
    {
        foreach (var player in _game.Players)
        {
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is Permanent permanent && permanent.Ref == reference) return permanent;
            }
        }
        return null;
    }

    private Player? PlayerOf(Guid id)
    {
        foreach (var player in _game.Players)
        {
            if (player.Id == id) return player;
        }
        return null;
    }

    /// <summary>The players after the attacking player in turn order (CR 101.4:
    /// APNAP order without its first, the active player).</summary>
    private IEnumerable<Player> PlayersAfterTheAttackingPlayer()
    {
        return Services.ApnapOrdering.Players(_game.Players, PlayerOf(AttackingPlayerId)).Skip(1);
    }
}
