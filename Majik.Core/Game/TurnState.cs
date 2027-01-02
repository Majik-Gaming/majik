using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using System.Collections.Generic;

namespace Majik.Core.Game;

/// <summary>
/// Per-turn event tally. Reset at the start of each turn (Rule 800 series).
/// Cards and abilities consult this to enable conditional triggers and costs
/// (revolt — Rule 702.104, connive X, opponent-draw watchers, etc.).
///
/// Owned by <see cref="TurnDriver"/>; counters are incremented by subscribing
/// to <see cref="Majik.Core.Events.CardMovedEvent"/> and
/// <see cref="Majik.Core.Events.CardDrawnEvent"/> on the game's event bus.
/// Damage is recorded where it is dealt (<see cref="Effects.DamageFunnel"/>).
/// </summary>
public sealed partial class TurnState
{
    internal int ChoiceStep { get; set; }

    internal CleanupLifetime UntilCleanup { get; private set; }

    internal void ExpireAtCleanup() => UntilCleanup = UntilCleanup.Next();

    /// <summary>Total number of creatures that died this turn (Rule 700.4).</summary>
    public int CreaturesDiedThisTurn { get; private set; }

    /// <summary>CR 700.4 — nontoken creatures whose battlefield move went to a graveyard this turn.</summary>
    internal int NontokenCreaturesDiedThisTurn { get; private set; }

    /// <summary>Artifacts put into graveyards from the battlefield this turn, tokens too (CR 111.7).</summary>
    internal int ArtifactsPutIntoGraveyardsThisTurn { get; private set; }

    internal void RecordArtifactPutIntoGraveyard() => ArtifactsPutIntoGraveyardsThisTurn++;

    /// <summary>
    /// Total number of attacking creatures declared this turn (CR 508.1),
    /// CUMULATIVE across every combat phase the turn contained. Reset each turn.
    /// Updated by the combat declaration before attack triggers are checked (CR 508.1k, 508.1m).
    ///
    /// <para>This is the turn SUM — NOT the right value for "number of attacking
    /// creatures" effects (Raffine, Scheming Seer), which CR 508.1 scopes to the
    /// CURRENT combat. On an extra-combat turn (Aggravated Assault, Relentless
    /// Assault, Combat Celebrant) this tally over-counts the current combat.
    /// Use <see cref="AttackersDeclaredThisCombat"/> for current-combat X.</para>
    /// </summary>
    public int AttackersDeclaredThisTurn { get; private set; }

    /// <summary>
    /// Number of attacking creatures declared in the CURRENT combat phase
    /// (CR 508.1). Reset at the beginning of each combat phase
    /// (<see cref="BeginCombat"/>, driven by <see cref="TurnDriver"/>) and
    /// accumulated by <see cref="RecordAttackersDeclared"/> as attackers are
    /// declared. This is the value "X = the number of attacking creatures"
    /// effects (Raffine, Scheming Seer; data-driven <c>attackers_this_turn</c>
    /// source) read, so extra-combat turns do not over-count X by summing both
    /// combats.
    /// </summary>
    public int AttackersDeclaredThisCombat { get; private set; }

    // CR 508.1: the creatures each player declared as attackers this turn, as the objects they were (CR 400.7), over every combat of the
    // turn. A creature declared in two combats is one; one put onto the battlefield attacking was never declared (CR 508.4). The one
    // record "you attacked with N or more creatures this turn" reads.
    private readonly Dictionary<Guid, HashSet<ObjectRef>> _attackersDeclaredBy = new();

    // CR 508.6: the opponents each player declared one or more attackers at this turn, over every combat of the turn. A planeswalker
    // or battle attacked adds no player. Null until the first player is attacked.
    private Dictionary<Guid, HashSet<Guid>>? _opponentsAttacked;

    /// <summary>CR 508.6. The opponents attacked by this player across all combats this turn.</summary>
    internal IReadOnlySet<Guid>? AttackedOpponentsOf(Player player) =>
        _opponentsAttacked is { } attacked && attacked.TryGetValue(player.Id, out var opponents) ? opponents : null;

    /// <summary>Records one creature as declared, before publishing any attack event (CR 508.1k, 508.1m).
    /// <paramref name="attackedOpponent"/> is the player it was declared attacking, or null when it was declared
    /// attacking a planeswalker or a battle (CR 508.6).</summary>
    internal void RecordAttackerDeclared(Guid attackingPlayer, ObjectRef attacker, Guid? attackedOpponent)
    {
        RecordAttackersDeclared(1);
        if (attackedOpponent is { } opponent)
        {
            _opponentsAttacked ??= new();
            if (!_opponentsAttacked.TryGetValue(attackingPlayer, out var attacked))
                _opponentsAttacked[attackingPlayer] = attacked = new();
            attacked.Add(opponent);
        }

        if (!_attackersDeclaredBy.TryGetValue(attackingPlayer, out var seen)) _attackersDeclaredBy[attackingPlayer] = seen = new();
        seen.Add(attacker);
    }

    /// <summary>How many different creatures <paramref name="player"/> has declared as attackers this turn, in any combat (CR 508.1).</summary>
    internal int CreaturesDeclaredAsAttackersBy(Player player) =>
        _attackersDeclaredBy.TryGetValue(player.Id, out var seen) ? seen.Count : 0;

    /// <summary>CR 508.1, 508.4. Distinct declared attackers, even after a change of controller or another combat.</summary>
    internal int DistinctCreaturesDeclaredAsAttackers()
    {
        var count = 0;
        foreach (var (player, attackers) in _attackersDeclaredBy)
        {
            foreach (var attacker in attackers)
            {
                var seen = false;
                foreach (var (earlier, others) in _attackersDeclaredBy)
                {
                    if (earlier == player) break;
                    if (!others.Contains(attacker)) continue;
                    seen = true;
                    break;
                }
                if (!seen) count++;
            }
        }
        return count;
    }

    /// <summary>How many different opponents <paramref name="player"/> has attacked this turn (CR 508.6). One who has
    /// since left the game still counts (CR 800.4i).</summary>
    internal int OpponentsAttackedThisTurnBy(Player player) =>
        _opponentsAttacked is { } attacked && attacked.TryGetValue(player.Id, out var opponents) ? opponents.Count : 0;

    internal bool HasAttackedThisTurn(Player player, Player opponent) =>
        _opponentsAttacked is { } attacked && attacked.TryGetValue(player.Id, out var opponents) && opponents.Contains(opponent.Id);

    /// <summary>Combat phases begun this turn (CR 506.1): 1 during the first.</summary>
    public int CombatPhasesThisTurn { get; private set; }

    // #5774 — the turn's damage, one row for each damage event, in order (CR 120.3). The one
    // record of it: a "dealt damage by" question is a query on these rows.
    private readonly List<DamageDealt> _damage = new();
    private ObjectDamageIndex? _objectDamage;
    private List<(int Index, CombatPriceSource Source)>? _combatPrices;

    internal bool TracksCombatPrices => _combatPrices is not null;
    internal void TrackCombatPrices() => _combatPrices ??= [];

    internal bool PaidByCombatDamage(Player player, ICard spell, AlternativePriceKeyword keyword)
    {
        if (_combatPrices is null) return false;
        foreach (var (index, source) in _combatPrices)
        {
            if (_damage[index].SourceController != player.Id) continue;
            if (keyword == AlternativePriceKeyword.Freerunning ? source.Commander || source.Assassin : source.SharesCreatureType(spell))
                return true;
        }
        return false;
    }

    /// <summary>Records damage that was dealt. <see cref="Effects.DamageFunnel"/>, the one place
    /// damage is dealt, calls this with the amount left after prevention, replacement and
    /// redirection (CR 614, 615).</summary>
    internal void RecordDamage(in DamageDealt damage, CombatPriceSource? combatPrice = null)
    {
        if (combatPrice is { } source) _combatPrices?.Add((_damage.Count, source));
        _damage.Add(damage);
        DamageVersion++;
    }

    internal long DamageVersion { get; private set; }
    internal int DamageCount => _damage.Count;

    internal void ReverseDamage(int start, int count)
    {
        if (count == 0) return;
        _damage.RemoveRange(start, count);
        _objectDamage = null;
        if (_combatPrices is { Count: > 0 } prices)
        {
            prices.RemoveAll(entry => entry.Index >= start && entry.Index < start + count);
            for (var i = 0; i < prices.Count; i++)
                if (prices[i].Index >= start + count) prices[i] = (prices[i].Index - count, prices[i].Source);
        }
        DamageVersion++;
    }

    /// <summary>CR 702.54a–b, 120.3 — actual damage to opposing seats this turn.</summary>
    internal int DamageDealtToOpponents(Player controller)
    {
        if (controller.Game is not { } game) return 0;
        var total = 0;
        foreach (var row in _damage)
            if (row.Amount > 0 && row.Player is { } seat && game.AreOpponents(controller.Id, seat))
                total = checked(total + row.Amount);
        return total;
    }

    /// <summary>CR 120.3, 102.3 — the most damage any one opponent of <paramref name="you"/> was dealt this turn, by any sources, combat or
    /// not, after prevention and replacement: "an opponent was dealt 7 or more damage this turn" asks it. Damage to a planeswalker or a battle
    /// is no player's, and damage a player took before they left the game still counts (CR 800.4i, the opponent is who they were).</summary>
    internal int MostDamageDealtToOneOpponent(Player you)
    {
        if (_damage.Count == 0 || you.Game is not { } game) return 0;
        Dictionary<Guid, int>? byPlayer = null;
        var most = 0;
        foreach (var row in _damage)
        {
            if (row.Amount <= 0 || row.Player is not { } seat || !game.AreOpponents(you.Id, seat)) continue;
            byPlayer ??= new Dictionary<Guid, int>();
            var total = byPlayer[seat] = checked(byPlayer.GetValueOrDefault(seat) + row.Amount);
            if (total > most) most = total;
        }
        return most;
    }

    /// <summary>CR 120.3, 608.2h — the damage dealt this turn to <paramref name="recipient"/> (an object, CR 400.7) by sources
    /// <paramref name="controller"/> controlled as each dealt it.</summary>
    internal int DamageDealtToBy(ObjectRef recipient, Guid controller)
    {
        var total = 0;
        foreach (var row in _damage)
            if (row.Object == recipient && row.SourceController == controller) total = checked(total + row.Amount);
        return total;
    }

    /// <summary>Whether <paramref name="source"/> (an object, CR 400.7) has dealt
    /// <paramref name="player"/> damage this turn: combat damage (CR 510) or noncombat.</summary>
    public bool WasDealtDamageBy(Player player, ObjectRef source, bool combat)
    {
        ArgumentNullException.ThrowIfNull(player);
        foreach (var row in _damage)
            if (row.Combat == combat && row.Player == player.Id && !row.UnknownSource && row.Source == source) return true;
        return false;
    }

    /// <summary><see cref="WasDealtDamageBy(Player, ObjectRef, bool)"/> for a creature,
    /// planeswalker or battle.</summary>
    public bool WasDealtDamageBy(ObjectRef recipient, ObjectRef source, bool combat)
        => ObjectDamage()?.DealtBy(recipient, source, combat) == true;

    internal bool WasDealtDamageBy(ObjectRef recipient, ObjectRef source)
    {
        var index = ObjectDamage();
        return index is not null && (index.DealtBy(recipient, source, combat: true)
            || index.DealtBy(recipient, source, combat: false));
    }

    internal long DamageReceivedBy(ObjectRef recipient) => ObjectDamage()?.ReceivedBy(recipient) ?? 0;

    private ObjectDamageIndex? ObjectDamage()
    {
        if (_damage.Count == 0) return null;
        _objectDamage ??= new();
        _objectDamage.Advance(_damage);
        return _objectDamage;
    }

    // Derived from the existing damage rows, only for a game with a permanent damage query.
    // Each query processes just the rows appended since the previous query, regardless of batch size.
    private sealed class ObjectDamageIndex
    {
        private readonly Dictionary<ObjectRef, long> _totals = new();
        private readonly HashSet<(ObjectRef Recipient, ObjectRef Dealer, bool Combat)> _dealers = new();
        private int _indexed;

        internal void Advance(List<DamageDealt> rows)
        {
            for (; _indexed < rows.Count; _indexed++)
            {
                var row = rows[_indexed];
                if (row.Object is not { } recipient) continue;
                _totals[recipient] = _totals.GetValueOrDefault(recipient) + row.Amount;
                if (!row.UnknownSource) _dealers.Add((recipient, row.Source, row.Combat));
            }
        }

        internal long ReceivedBy(ObjectRef recipient) => _totals.GetValueOrDefault(recipient);

        internal bool DealtBy(ObjectRef recipient, ObjectRef dealer, bool combat) =>
            _dealers.Contains((recipient, dealer, combat));
    }


    /// <summary>How many players have been dealt combat damage this turn (CR 510.2), a player who
    /// has since left the game included.</summary>
    public int PlayersDealtCombatDamageThisTurn
    {
        get
        {
            var players = new HashSet<Guid>();
            foreach (var row in _damage)
                if (row.Combat && row.Player is { } player) players.Add(player);
            return players.Count;
        }
    }

    /// <summary>Total number of permanents that left the battlefield this turn.</summary>
    public int PermanentsLeftBattlefieldThisTurn { get; private set; }

    private readonly Dictionary<Guid, (int Died, int Left)> _creatureExitsByController = new();
    private readonly Dictionary<Guid, int> _permanentsLeftByController = new();
    private readonly Dictionary<Guid, int> _cardsDrawnByPlayer = new();

    // #3593 — the turn's casts, one entry for each, in the order they were cast (CR 601.2i).
    // The one record of them: "cast before it" (CR 702.40a) is a query on the order.
    private readonly List<SpellCast> _spellsCast = new();

    // The same casts by caster, so a per-player count costs one lookup (cost pricing asks it
    // for every offer). An index of _spellsCast: only Add and Reindex write it.
    private readonly Dictionary<Guid, SpellTally> _spellTallies = new();

    // Per-player count of lands that have entered the battlefield under
    // their control this turn. Read by landfall-conditional spells
    // (Searing Blaze — CR 702.142 / "Whenever a land you control enters")
    // that need to ask the question "did a land enter under this player's
    // control this turn?" at spell resolution rather than via a printed
    // landfall trigger.
    private readonly Dictionary<Guid, int> _landsEnteredByController = new();

    // CR 400.7, 110.2 — the nonland permanents that entered under each player's control this turn, one for each
    // entry (a permanent that left and came back counts again), judged by the types it entered with (Celebration).
    private readonly Dictionary<Guid, int> _nonlandEntriesByController = new();

    // Tells the game that the count changed, so a condition on it is asked again. Wired by GameServices.
    internal Action? NonlandEntriesChanged;

    // Per-player count of cards cycled this turn (CR 702.32). Driven by
    // CardCycledEvent subscribers (TurnDriver). Read by Hollow One's
    // self-cost-reduction reducer ("This spell costs {2} less to cast for
    // each card you've cycled or discarded this turn").
    private readonly Dictionary<Guid, int> _cyclesByPlayer = new();

    // Per-player count of cards discarded this turn (CR 701.9a). Driven by
    // DiscardedEvent (TurnDriver), published once per committed discard: by a
    // cost, an effect, the cleanup step or cycling, wherever the card goes.
    // Read by QuantityDef.TurnCount and DiscardedThisTurnAlternativeCost.
    private readonly Dictionary<Guid, int> _discardsByPlayer = new();

    // CR 400.7, 702.26d. Each committed battlefield incarnation that entered this turn.
    // An ability can still ask about its original source after it leaves. A copy of the game knows a token
    // that has ceased to exist by its reference alone.
    private readonly Dictionary<ObjectRef, Permanent?> _permanentsEnteredThisTurn = new();

    // One arrival per card that moved to a graveyard from a tracked zone this turn (CR 400.7, 404.1).
    private readonly Dictionary<Guid, (int Incarnation, ZoneType Origin)> _graveyardArrivals = new();

    /// <summary>
    /// How many creatures controlled by <paramref name="player"/> died this turn.
    /// </summary>
    public int CreaturesDiedByController(Player player) =>
        _creatureExitsByController.GetValueOrDefault(player.Id).Died;

    /// <summary>How many creatures controlled by <paramref name="player"/> left the battlefield this turn.</summary>
    public int CreaturesLeftByController(Player player) =>
        _creatureExitsByController.GetValueOrDefault(player.Id).Left;

    /// <summary>
    /// How many permanents controlled by <paramref name="player"/> left the
    /// battlefield this turn (all permanent types, not just creatures).
    /// </summary>
    public int PermanentsLeftByController(Player player) =>
        _permanentsLeftByController.TryGetValue(player.Id, out var v) ? v : 0;

    /// <summary>
    /// How many cards <paramref name="player"/> has drawn this turn.
    /// </summary>
    public int CardsDrawnByPlayer(Player player) =>
        _cardsDrawnByPlayer.TryGetValue(player.Id, out var v) ? v : 0;

    /// <summary>
    /// Whether revolt is active for <paramref name="player"/> — i.e. at least one
    /// permanent they controlled left the battlefield this turn (Rule 702.104a).
    /// </summary>
    public bool RevoltActive(Player player) => PermanentsLeftByController(player) > 0;

    /// <summary>Records a creature going from the battlefield to a graveyard (Rule 700.4).</summary>
    public void RecordCreatureDied(Player? formerController) =>
        RecordCreatureLeftBattlefield(formerController, died: true);

    internal void RecordCreatureLeftBattlefield(Player? formerController, bool died, bool token = false)
    {
        var deaths = died ? 1 : 0;
        CreaturesDiedThisTurn += deaths;
        if (died && !token) NontokenCreaturesDiedThisTurn++;
        if (formerController != null)
        {
            var previous = _creatureExitsByController.GetValueOrDefault(formerController.Id);
            _creatureExitsByController[formerController.Id] = (previous.Died + deaths, previous.Left + 1);
        }
    }

    /// <summary>
    /// Called at the start of each combat phase (CR 506.1), before any attacker
    /// is declared, to reset the per-combat attacker tally
    /// (<see cref="AttackersDeclaredThisCombat"/>). Driven by
    /// <see cref="TurnDriver"/> at the beginning-of-combat step so an
    /// extra-combat turn (Aggravated Assault etc.) counts each combat's
    /// attackers independently for current-combat X effects (CR 508.1). The
    /// turn-cumulative <see cref="AttackersDeclaredThisTurn"/> is left untouched.
    /// </summary>
    public void BeginCombat()
    {
        CombatPhasesThisTurn++;
        AttackersDeclaredThisCombat = 0;
    }

    /// <summary>
    /// Called when attackers are declared (CR 508.1). Adds the number of
    /// declared attacking creatures to BOTH the turn-cumulative tally
    /// (<see cref="AttackersDeclaredThisTurn"/>) and the current-combat tally
    /// (<see cref="AttackersDeclaredThisCombat"/>, reset at each combat begin via
    /// <see cref="BeginCombat"/>). Dynamic-X "number of attacking creatures"
    /// effects (Raffine, Scheming Seer) read the per-combat value so extra-combat
    /// turns do not over-count. Negative / zero counts are ignored.
    /// </summary>
    public void RecordAttackersDeclared(int count)
    {
        if (count > 0)
        {
            AttackersDeclaredThisTurn += count;
            AttackersDeclaredThisCombat += count;
        }
    }

    /// <summary>
    /// Called when any permanent leaves the battlefield (to any zone).
    /// Increments both the global counter and the per-controller bucket.
    /// </summary>
    public void RecordPermanentLeftBattlefield(Player? formerController)
    {
        PermanentsLeftBattlefieldThisTurn++;
        if (formerController != null)
        {
            _permanentsLeftByController[formerController.Id] =
                _permanentsLeftByController.GetValueOrDefault(formerController.Id) + 1;
        }
    }

    /// <summary>CR 400.7: only the resulting graveyard object inherits the move's origin.</summary>
    internal void RecordGraveyardArrival(ObjectRef arrived, ZoneType origin) =>
        _graveyardArrivals[arrived.CardId] = (arrived.Incarnation, origin);

    internal bool WasPutIntoGraveyardThisTurn(ObjectRef card, ZoneType origin) =>
        _graveyardArrivals.TryGetValue(card.CardId, out var arrival) && arrival == (card.Incarnation, origin);

    /// <summary>
    /// Called when a player draws a card.
    /// </summary>
    public void RecordCardDrawn(Player player)
    {
        _cardsDrawnByPlayer[player.Id] =
            _cardsDrawnByPlayer.GetValueOrDefault(player.Id) + 1;
        player.Game?.Services.Effects.PlayerFactsChanged(Effects.GrantMutation.Draws);
    }

    /// <summary>
    /// Records that <paramref name="caster"/> cast a spell (CR 601.2i). The one
    /// writer is <see cref="TurnDriver"/>, on <c>SpellCastEvent</c>: a copy that
    /// is not cast raises none and is not recorded (CR 707.10), a cast copy is
    /// (CR 707.12). What was cast is kept as it was then.
    /// </summary>
    /// <param name="colors">Its colours (CR 105).</param>
    /// <param name="spell">The card's object on the stack (CR 400.7), which
    /// <see cref="SpellsCastBefore"/> is asked about.</param>
    public void RecordSpellCast(
        Player caster,
        IReadOnlySet<ManaColor> colors,
        bool isNoncreatureSpell = false,
        bool isInstantOrSorcery = false,
        bool isArtifact = false,
        ObjectRef spell = default,
        bool treasureManaSpent = false, bool fromExile = false, bool isHistoric = false)
    {
        if (caster == null) return;
        caster.RecordSpellCast();
        if (isInstantOrSorcery) caster.RecordInstantOrSorceryCast();

        var traits = isNoncreatureSpell ? SpellCastTraits.None : SpellCastTraits.Creature;
        if (isInstantOrSorcery) traits |= SpellCastTraits.InstantOrSorcery;
        if (isArtifact) traits |= SpellCastTraits.Artifact;
        if (treasureManaSpent) traits |= SpellCastTraits.TreasureMana;
        if (fromExile) traits |= SpellCastTraits.FromExile;
        if (isHistoric) traits |= SpellCastTraits.Historic;
        var mask = SpellColors.None;
        if (colors is { Count: > 0 })
            foreach (var colour in colors) mask |= Flag(colour);

        var cast = new SpellCast(caster.Id, spell, traits, mask);
        _spellsCast.Add(cast);
        Tally(cast);
        // Refresh effects that count casts after the whole record is available (CR 601.2i).
        caster.Game?.Services.Effects.BumpGeneration(Effects.GrantMutation.SpellsCast);
    }

    /// <summary>The spells cast this turn, by every player, first cast first.</summary>
    public IReadOnlyList<SpellCast> SpellsCast => _spellsCast;

    /// <summary>How many spells have been cast this turn, whoever cast them.</summary>
    public int SpellsCastThisTurnByAnyone => _spellsCast.Count;

    /// <summary>
    /// How many spells were cast this turn before <paramref name="spell"/>, by any
    /// player (CR 702.40a), whatever became of them since. All of them when
    /// <paramref name="spell"/> is not one of this turn's casts.
    /// </summary>
    public int SpellsCastBefore(ObjectRef spell)
    {
        for (var i = 0; i < _spellsCast.Count; i++)
            if (_spellsCast[i].Spell == spell) return i;
        return _spellsCast.Count;
    }

    internal bool HasCastFromExile(Player caster) => _spellTallies.GetValueOrDefault(caster.Id).FromExile;

    private void Tally(in SpellCast cast)
    {
        var tally = _spellTallies.GetValueOrDefault(cast.Caster);
        tally.All++;
        if ((cast.Traits & SpellCastTraits.Creature) == 0) tally.Noncreature++;
        if ((cast.Traits & SpellCastTraits.InstantOrSorcery) != 0) tally.InstantOrSorcery++;
        if ((cast.Traits & SpellCastTraits.Historic) != 0) tally.Historic++;
        tally.Colors |= cast.Colors;
        tally.TreasureMana |= (cast.Traits & SpellCastTraits.TreasureMana) != 0;
        tally.FromExile |= (cast.Traits & SpellCastTraits.FromExile) != 0;
        _spellTallies[cast.Caster] = tally;
    }

    private void Reindex()
    {
        _spellTallies.Clear();
        foreach (var cast in _spellsCast) Tally(cast);
    }

    private static SpellColors Flag(ManaColor colour) => colour switch
    {
        ManaColor.White => SpellColors.White,
        ManaColor.Blue => SpellColors.Blue,
        ManaColor.Black => SpellColors.Black,
        ManaColor.Red => SpellColors.Red,
        ManaColor.Green => SpellColors.Green,
        // CR 105.4 — colorless is not a colour; generic mana is none.
        _ => SpellColors.None,
    };

    /// <summary>
    /// Called when a land enters the battlefield under
    /// <paramref name="controller"/>'s control. Increments the per-controller
    /// landfall tally. Read by Searing Blaze and other "if you had a land
    /// enter the battlefield under your control this turn" gates.
    /// </summary>
    public void RecordLandEnteredBattlefield(Player? controller)
    {
        if (controller == null) return;
        _landsEnteredByController[controller.Id] =
            _landsEnteredByController.GetValueOrDefault(controller.Id) + 1;
    }

    /// <summary>
    /// How many lands have entered under <paramref name="player"/>'s control
    /// this turn. Returns 0 if <paramref name="player"/> is null or has not
    /// had any lands enter this turn.
    /// </summary>
    public int LandsEnteredByController(Player player) =>
        player == null
            ? 0
            : _landsEnteredByController.TryGetValue(player.Id, out var v) ? v : 0;

    /// <summary>
    /// Convenience predicate: "did <paramref name="player"/> have a land
    /// enter the battlefield under their control this turn?" Read by
    /// Searing Blaze's landfall gate at resolution.
    /// </summary>
    public bool LandEnteredThisTurn(Player player) =>
        LandsEnteredByController(player) > 0;

    /// <summary>One nonland permanent entered under <paramref name="controller"/>'s control (CR 400.7). The caller
    /// records every entry of one event and then refreshes the game once; it is not announced here.</summary>
    internal void RecordNonlandEntry(Player controller) =>
        _nonlandEntriesByController[controller.Id] = _nonlandEntriesByController.GetValueOrDefault(controller.Id) + 1;

    /// <summary>How many nonland permanents have entered under <paramref name="player"/>'s control this turn.</summary>
    public int NonlandEntriesOf(Player player) => _nonlandEntriesByController.GetValueOrDefault(player.Id);

    /// <summary>
    /// Called when a permanent enters the battlefield. Records the specific
    /// <see cref="Permanent"/> incarnation in the per-turn ledger so
    /// resolution-time scans ("creatures that entered the battlefield this
    /// turn" — Force of Despair) can filter precisely. Idempotent: adding
    /// the same incarnation twice is a no-op.
    /// </summary>
    public void RecordPermanentEnteredBattlefield(Permanent permanent)
    {
        if (permanent == null) return;
        _permanentsEnteredThisTurn.TryAdd(permanent.Ref, permanent);
    }

    /// <summary>
    /// Snapshot of all permanents that entered the battlefield this turn,
    /// regardless of controller / current zone. Callers filter further
    /// (e.g. Force of Despair — still on battlefield + Creature card type).
    /// Returned as a read-only view; mutating the underlying set requires
    /// going through <see cref="RecordPermanentEnteredBattlefield"/> /
    /// <see cref="Reset"/>.
    /// </summary>
    public IReadOnlyCollection<Permanent> PermanentsEnteredThisTurn =>
        [.. _permanentsEnteredThisTurn.Values.OfType<Permanent>()];

    internal bool AnyEntryThisTurn => _permanentsEnteredThisTurn.Count != 0;

    internal void ClearEntryHistory() => _permanentsEnteredThisTurn.Clear();

    internal bool DidEnterThisTurn(ObjectRef entry) => AnyEntryThisTurn && _permanentsEnteredThisTurn.ContainsKey(entry);

    /// <summary>
    /// Convenience predicate: did <paramref name="permanent"/> enter the
    /// battlefield this turn? Checks its current incarnation against the ledger.
    /// </summary>
    public bool DidEnterThisTurn(Permanent permanent) =>
        permanent != null && DidEnterThisTurn(permanent.Ref);

    /// <summary>
    /// Called when <paramref name="player"/> cycles a card (CR 702.32).
    /// Fed by <see cref="Majik.Core.Events.CardCycledEvent"/> subscribers
    /// in <see cref="TurnDriver"/>.
    /// </summary>
    public void RecordCardCycled(Player? player)
    {
        if (player == null) return;
        _cyclesByPlayer[player.Id] =
            _cyclesByPlayer.GetValueOrDefault(player.Id) + 1;
    }

    /// <summary>
    /// How many cards <paramref name="player"/> has cycled this turn.
    /// </summary>
    public int CyclesByPlayer(Player player) =>
        player == null
            ? 0
            : _cyclesByPlayer.TryGetValue(player.Id, out var v) ? v : 0;

    /// <summary>
    /// Called when <paramref name="player"/> discards a card (CR 701.9a).
    /// Fed by <see cref="Majik.Core.Events.DiscardedEvent"/> in
    /// <see cref="TurnDriver"/>.
    /// </summary>
    public void RecordCardDiscarded(Player? player)
    {
        if (player == null) return;
        _discardsByPlayer[player.Id] =
            _discardsByPlayer.GetValueOrDefault(player.Id) + 1;
    }

    /// <summary>
    /// How many cards <paramref name="player"/> has discarded this turn.
    /// </summary>
    public int DiscardsByPlayer(Player player) =>
        player == null
            ? 0
            : _discardsByPlayer.TryGetValue(player.Id, out var v) ? v : 0;

    /// <summary>Whether <paramref name="player"/> has cast a spell this turn that mana from a Treasure was spent to cast,
    /// whatever became of it since (CR 601.2i).</summary>
    public bool HasCastWithTreasureMana(Player player) =>
        _spellTallies.GetValueOrDefault(player.Id).TreasureMana;

    /// <summary>
    /// Number of spells <paramref name="player"/> has cast this turn. Read by
    /// Damping Sphere's "+{1} per other spell cast this turn" rider — cost
    /// calculation runs before the announcing spell is recorded, so the value
    /// is the count of OTHER spells already cast.
    /// </summary>
    public int SpellsCastByPlayer(Player player) =>
        player == null ? 0 : _spellTallies.GetValueOrDefault(player.Id).All;

    /// <summary>
    /// Number of NONCREATURE spells <paramref name="player"/> has cast this
    /// turn (CR 205.3 / 302.1). Read by Magebane Lizard's trigger — "deals
    /// damage to that player equal to the number of noncreature spells they've
    /// cast this turn". The cast is recorded before the trigger resolves, so the
    /// value is >= 1 at the trigger's resolution.
    /// </summary>
    public int NoncreatureSpellsCastByPlayer(Player player) =>
        player == null ? 0 : _spellTallies.GetValueOrDefault(player.Id).Noncreature;

    /// <summary>Number of instant and sorcery spells <paramref name="player"/> has cast this turn, as each was as it was cast
    /// (CR 601.2i).</summary>
    internal int InstantOrSorcerySpellsCastByPlayer(Player player) =>
        player == null ? 0 : _spellTallies.GetValueOrDefault(player.Id).InstantOrSorcery;

    internal int HistoricSpellsCastByPlayer(Player player) => _spellTallies.GetValueOrDefault(player.Id).Historic;

    /// <summary>
    /// True if any player other than <paramref name="viewer"/> has cast a
    /// spell of at least one of the given <paramref name="colors"/> this
    /// turn. Used by Veil of Summer's conditional draw clause.
    /// </summary>
    public bool OpponentCastSpellOfColor(Player viewer, params ManaColor[] colors)
    {
        if (viewer == null || colors == null || colors.Length == 0) return false;
        var mask = SpellColors.None;
        foreach (var colour in colors) mask |= Flag(colour);
        foreach (var (caster, tally) in _spellTallies)
            if (caster != viewer.Id && (tally.Colors & mask) != 0) return true;
        return false;
    }

    /// <summary>
    /// Simulation-only: copy all per-turn tallies from <paramref name="src"/>
    /// into this (empty) TurnState, remapping player Guid keys and card/permanent
    /// references via the provided maps.
    ///
    /// <para>Player.Id is NOT preserved across <see cref="Majik.Core.Players.Player.CloneEmpty"/>;
    /// the clone gets a fresh Guid. Therefore every dictionary key that was an
    /// original player's Id must be translated to the clone's Id, using
    /// <paramref name="playerMap"/> (original Player → clone Player).</para>
    ///
    /// <para>Reference sets that hold <see cref="Permanent"/> / <see cref="ICard"/>
    /// are remapped through <paramref name="cardMap"/> (InstanceId → cloned ICard).</para>
    /// </summary>
    internal void CopyFrom(
        TurnState src,
        IReadOnlyDictionary<Guid, ICard> cardMap,
        IReadOnlyDictionary<Player, Player> playerMap)
    {
        // Build a fast original-Id → clone-Id lookup.
        var idRemap = new Dictionary<Guid, Guid>(playerMap.Count);
        foreach (var (orig, clone) in playerMap)
            idRemap[orig.Id] = clone.Id;

        // ── Scalar globals ───────────────────────────────────────────────────
        _entriesThisTurn = src._entriesThisTurn;
        _lastTurn = src._lastTurn;
        _mostSpellsCastLastTurn = src._mostSpellsCastLastTurn;
        ChoiceStep = src.ChoiceStep;
        UntilCleanup = src.UntilCleanup;
        CreaturesDiedThisTurn = src.CreaturesDiedThisTurn;
        NontokenCreaturesDiedThisTurn = src.NontokenCreaturesDiedThisTurn;
        ArtifactsPutIntoGraveyardsThisTurn = src.ArtifactsPutIntoGraveyardsThisTurn;
        AttackersDeclaredThisTurn = src.AttackersDeclaredThisTurn;
        AttackersDeclaredThisCombat = src.AttackersDeclaredThisCombat;
        CombatPhasesThisTurn = src.CombatPhasesThisTurn;
        foreach (var (origId, attackers) in src._attackersDeclaredBy)
            _attackersDeclaredBy[idRemap.TryGetValue(origId, out var copiedId) ? copiedId : origId] = new HashSet<ObjectRef>(attackers);
        if (src._opponentsAttacked is { } attacked)
        {
            _opponentsAttacked = new(attacked.Count);
            foreach (var (origId, opponents) in attacked)
                _opponentsAttacked[Mapped(origId)] = opponents.Select(Mapped).ToHashSet();
        }
        // An ObjectRef is the same in a copy (ObjectRef.CardId); only the player ids differ.
        foreach (var row in src._damage)
            _damage.Add(row with { Player = Copied(row.Player), SourceController = Copied(row.SourceController) });
        if (src._playersWhoFlipped is { Count: > 0 } flippers)
            _playersWhoFlipped = flippers.Select(Mapped).ToHashSet();
        if (src._combatPrices is { } prices) _combatPrices = [.. prices];
        PermanentsLeftBattlefieldThisTurn = src.PermanentsLeftBattlefieldThisTurn;

        Guid? Copied(Guid? seat) => seat is { } id && idRemap.TryGetValue(id, out var clone) ? clone : seat;
        Guid Mapped(Guid seat) => idRemap.TryGetValue(seat, out var clone) ? clone : seat;

        // ── Guid-keyed counter dictionaries — remap keys ─────────────────────
        CopyRemapCounters(src._creatureExitsByController,  _creatureExitsByController,  idRemap);
        CopyRemapCounters(src._permanentsLeftByController, _permanentsLeftByController, idRemap);
        CopyRemapCounters(src._cardsDrawnByPlayer,         _cardsDrawnByPlayer,         idRemap);
        CopyRemapCounters(src._landsEnteredByController,   _landsEnteredByController,   idRemap);
        CopyRemapCounters(src._nonlandEntriesByController, _nonlandEntriesByController, idRemap);
        CopyRemapCounters(src._cyclesByPlayer,             _cyclesByPlayer,             idRemap);
        CopyRemapCounters(src._discardsByPlayer,           _discardsByPlayer,           idRemap);

        // ── Spells cast, in order ────────────────────────────────────────────
        if (src._spellsCast.Count > 0)
        {
            _spellsCast.EnsureCapacity(src._spellsCast.Count);
            foreach (var cast in src._spellsCast)
                _spellsCast.Add(idRemap.TryGetValue(cast.Caster, out var caster) ? cast with { Caster = caster } : cast);
            Reindex();
        }

        // Forks preserve object references. A face-down permanent has the reference of the card under it (CR 708.2).
        foreach (var (entry, permanent) in src._permanentsEnteredThisTurn)
            _permanentsEnteredThisTurn.TryAdd(entry, permanent is not null ? cardMap.GetValueOrDefault(permanent.InstanceId) as Permanent : null);

        // Forks preserve object references. The dictionaries remain independent after copying.
        foreach (var (cardId, arrival) in src._graveyardArrivals)
            if (cardMap.ContainsKey(cardId)) _graveyardArrivals[cardId] = arrival;
    }

    private static void CopyRemapCounters<T>(
        Dictionary<Guid, T> src,
        Dictionary<Guid, T> dst,
        Dictionary<Guid, Guid> idRemap)
    {
        foreach (var (origId, count) in src)
        {
            var mappedId = idRemap.TryGetValue(origId, out var cId) ? cId : origId;
            dst[mappedId] = count;
        }
    }

    /// <summary>CR 734.1 — the action returned makes this turn's counts what they are now.</summary>
    internal Action RememberForReversal()
    {
        var (died, nontokenDied, left) = (CreaturesDiedThisTurn, NontokenCreaturesDiedThisTurn, PermanentsLeftBattlefieldThisTurn);
        var artifacts = ArtifactsPutIntoGraveyardsThisTurn;
        var creatureEntries = CreatureEntryFlags();
        var damages = _damage.Count;
        var casts = _spellsCast.Count;
        var restore = new List<Action>();
        Keep(_creatureExitsByController);
        Keep(_permanentsLeftByController);
        Keep(_cardsDrawnByPlayer);
        Keep(_landsEnteredByController);
        Keep(_nonlandEntriesByController);
        Keep(_cyclesByPlayer);
        Keep(_discardsByPlayer);
        var entered = _permanentsEnteredThisTurn.ToArray();
        Keep(_graveyardArrivals);
        return () =>
        {
            (CreaturesDiedThisTurn, NontokenCreaturesDiedThisTurn, PermanentsLeftBattlefieldThisTurn) = (died, nontokenDied, left);
            ArtifactsPutIntoGraveyardsThisTurn = artifacts;
            RestoreCreatureEntryFlags(creatureEntries);
            if (_damage.Count > damages) ReverseDamage(damages, _damage.Count - damages);
            if (_spellsCast.Count > casts)
            {
                _spellsCast.RemoveRange(casts, _spellsCast.Count - casts);
                Reindex();
            }
            var entries = EntryTotal();
            foreach (var each in restore) each();
            _permanentsEnteredThisTurn.Clear();
            foreach (var (entry, permanent) in entered) _permanentsEnteredThisTurn.Add(entry, permanent);
            // Counts only rise between a snapshot and its reversal, so an unchanged total is an unchanged count.
            if (EntryTotal() != entries) NonlandEntriesChanged?.Invoke();
        };

        void Keep<T>(Dictionary<Guid, T> counts)
        {
            if (counts.Count == 0) { restore.Add(counts.Clear); return; }
            var was = counts.ToArray();
            restore.Add(() =>
            {
                counts.Clear();
                foreach (var (seat, count) in was) counts[seat] = count;
            });
        }
    }

    private int EntryTotal()
    {
        var total = 0;
        foreach (var count in _nonlandEntriesByController.Values) total += count;
        return total;
    }

    /// <summary>
    /// Reset all counters at the start of each turn (called by
    /// <see cref="TurnDriver"/> before the untap step).
    /// </summary>
    public void Reset() => Reset(clearEntryHistory: true);

    internal void Reset(bool clearEntryHistory)
    {
        CreaturesDiedThisTurn = 0;
        NontokenCreaturesDiedThisTurn = 0;
        ArtifactsPutIntoGraveyardsThisTurn = 0;
        AttackersDeclaredThisTurn = 0;
        AttackersDeclaredThisCombat = 0;
        PermanentsLeftBattlefieldThisTurn = 0;
        CombatPhasesThisTurn = 0;
        _attackersDeclaredBy.Clear();
        _opponentsAttacked?.Clear();
        _damage.Clear();
        _objectDamage = null;
        _playersWhoFlipped?.Clear();
        _combatPrices?.Clear();
        DamageVersion++;
        _creatureExitsByController.Clear();
        _permanentsLeftByController.Clear();
        _cardsDrawnByPlayer.Clear();
        _spellsCast.Clear();
        _spellTallies.Clear();
        _landsEnteredByController.Clear();
        if (clearEntryHistory)
        {
            _entriesThisTurn = default;
            ClearEntryHistory();
        }
        _cyclesByPlayer.Clear();
        _discardsByPlayer.Clear();
        _graveyardArrivals.Clear();
        // Last: the refresh reads the game with the previous turn's facts cleared (CR 500.1).
        if (_nonlandEntriesByController.Count > 0)
        {
            _nonlandEntriesByController.Clear();
            NonlandEntriesChanged?.Invoke();
        }
    }
}

/// <summary>
/// One damage event of the turn (CR 120.3). Exactly one of <paramref name="Player"/> and
/// <paramref name="Object"/> is set.
/// </summary>
/// <param name="Source">The source, as the object it was (CR 400.7).</param>
/// <param name="Player">The <see cref="Players.Player.Id"/> of the player dealt the damage.</param>
/// <param name="Object">The creature, planeswalker or battle dealt the damage.</param>
/// <param name="Amount">The damage dealt, after prevention and replacement.</param>
/// <param name="Combat">Whether it was combat damage (CR 510).</param>
public readonly record struct DamageDealt(ObjectRef Source, Guid? Player, ObjectRef? Object, int Amount, bool Combat)
{
    internal bool UnknownSource { get; init; }

    /// <summary>The <see cref="Players.Player.Id"/> of the source's controller as the damage was dealt (CR 109.5, 608.2h);
    /// null for a source with none.</summary>
    public Guid? SourceController { get; init; }
}

/// <summary>One spell cast this turn (CR 601.2i), as it was cast.</summary>
/// <param name="Caster">The <see cref="Players.Player.Id"/> of the player who cast it.</param>
/// <param name="Spell">The card's object on the stack (CR 400.7).</param>
/// <param name="Traits">The card types a count of casts asks about.</param>
/// <param name="Colors">Its colours (CR 105).</param>
public readonly record struct SpellCast(Guid Caster, ObjectRef Spell, SpellCastTraits Traits, SpellColors Colors);

/// <summary>The card types of a spell that counts of casts ask about.</summary>
[Flags]
public enum SpellCastTraits : byte
{
    None = 0,
    Creature = 1,
    InstantOrSorcery = 2,
    Artifact = 4,
    /// <summary>Mana from a Treasure was spent to cast it (CR 106.3, 601.2h).</summary>
    TreasureMana = 8,
    FromExile = 16,
    Historic = 32,
}

/// <summary>The colours of a spell (CR 105.1).</summary>
[Flags]
public enum SpellColors : byte
{
    None = 0,
    White = 1,
    Blue = 2,
    Black = 4,
    Red = 8,
    Green = 16,
}

/// <summary>What one player has cast this turn: the index of the turn's casts.</summary>
internal struct SpellTally
{
    public int All;
    public int Noncreature;
    public int InstantOrSorcery;
    public int Historic;
    public SpellColors Colors;
    public bool TreasureMana;
    public bool FromExile;
}
