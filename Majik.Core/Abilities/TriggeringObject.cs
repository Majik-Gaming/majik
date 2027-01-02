using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>The object a trigger event named: the card and the object of it that
/// was meant. Moved since, it is a new object (CR 400.7), and what was meant is
/// read from its last known information (CR 608.2h).</summary>
public record TriggeringObject(Cards.Card Card, Cards.ObjectRef Object)
{
    /// <summary>CR 608.2h. An ordinary card leaving the graveyard need not leave a permanent or spell snapshot.</summary>
    internal sealed record Discarded(Cards.Card Card, Cards.ObjectRef Object, int ManaValueAtDiscard) : TriggeringObject(Card, Object);

    /// <summary>The former permanent and the first card it became, two distinct objects (CR 400.7e, 603.10a).</summary>
    internal sealed record Departure(Cards.Card Card, Cards.ObjectRef Object, Zones.ZoneType Destination) : TriggeringObject(Card, Object)
    {
        internal TriggeringObject? Arrival { get; init; }

        internal Cards.Card? CardAtDestination() => Arrival is { Card: { } arrived } && arrived.Ref == Arrival.Object
            && arrived.Zone == Destination && !arrived.HasLeftTheGame && arrived is not Cards.Permanent { IsToken: true }
                ? arrived : null;
    }

    /// <summary>Whether the card is still the named object in this zone (CR 400.7).</summary>
    /// <remarks>A discarded card with madness that was not cast counts in the graveyard as the card
    /// discarded (CR 400.7k).</remarks>
    public bool HasStayedIn(Zones.ZoneType zone) =>
        (zone == Zones.ZoneType.Battlefield ? Card.IsPresentOnBattlefield : Card.Zone == zone)
        && (Card.Ref == Object || Card.ReachedByMadnessFrom == Object);

    /// <summary>The named permanent while it is on the battlefield, else null. A face-down permanent turned face up since
    /// is still that object, under the card it represented (CR 708.8).</summary>
    internal Cards.Permanent? OnTheBattlefield =>
        Cards.TrackedObject.OnBattlefield(Card, Object);

    /// <summary>The names of this battlefield object, as it last existed if it left (CR 201.2, 608.2h).</summary>
    internal Cards.ObjectNames? BattlefieldNames => OnTheBattlefield is { } live
        ? Cards.CardNames.Current(live)
        : Cards.ObjectViews.LastSeen(Card, Object) is { Zone: Zones.ZoneType.Battlefield } departed ? departed.Names : null;

    /// <summary>Power and toughness of this battlefield object, including its last known values (CR 608.2h).</summary>
    internal (int? Power, int? Toughness) BattlefieldBody => Cards.ObjectViews.EntrantBodyOf(this);

    /// <summary>The controller of this battlefield object, using its last known information after it leaves.</summary>
    internal Player? BattlefieldControllerIn(Game.Game game) =>
        game.TryGet(Object) is Cards.Permanent { IsPresentOnBattlefield: true } current
            ? current.Controller
            : Cards.ObjectViews.LastSeen(Card, Object)?.Controller ?? game.LastKnown(Object)?.Controller;
}

/// <summary>
/// CR 508.1b, 802.2a — the attack a trigger event named: what one creature was
/// declared attacking, and the defending player of that attack. A combat has no
/// defender of its own: with several players each attacking creature has its
/// own (CR 802.2a, 802.3).
/// </summary>
/// <param name="DefendingPlayer">The player attacked, or the controller of the
/// planeswalker attacked (CR 508.5).</param>
/// <param name="Attacked">The player or planeswalker the creature was declared
/// attacking.</param>
/// <param name="AttackedObject">The object of <paramref name="Attacked"/> that
/// was meant, when it is a permanent (CR 400.7).</param>
public sealed record TriggeringAttack(Player? DefendingPlayer, object Attacked, Cards.ObjectRef? AttackedObject)
{
    internal static TriggeringAttack Of(Domain.DomainEvents.CreatureAttacksEvent attack) => new(
        attack.DefendingPlayer, attack.DefendingPlayerOrPlaneswalker,
        (attack.DefendingPlayerOrPlaneswalker as Cards.Permanent)?.Ref)
    {
        DeclaredPowerTotal = attack.DeclaredPowerTotal,
        Attacker = attack.Attacker.Ref,
    };

    /// <summary>The attacking creature, the one a reselection moves (CR 508.7).</summary>
    internal Cards.ObjectRef? Attacker { get; init; }

    // The permanent the creature was moved to has left the battlefield (CR 506.4c).
    private bool DefenderGone { get; init; }

    /// <summary>This attack as it is now: an ability of or about an attacking creature reads the player, planeswalker
    /// or battle it attacks as it asks (CR 508.5), which a reselection changes (CR 508.7a). "Attacked" the declared
    /// one stays in the event and the turn's record.</summary>
    internal TriggeringAttack Now(Combat.CombatState? combat)
    {
        if (Attacker is not { } attacker || combat?.ChangedTargetOf(attacker) is not { } now) return this;
        return this with
        {
            DefendingPlayer = now.DefendingPlayer,
            Attacked = now.Attacked ?? Attacked,
            AttackedObject = (now.Attacked as Cards.Permanent)?.Ref,
            DefenderGone = now.Attacked is null,
        };
    }

    /// <summary>The total power of the creatures declared as attackers in this attack's declaration, kept as it was then
    /// (CR 508.3a, 603.4); null when no declaration made the attack.</summary>
    internal long? DeclaredPowerTotal { get; init; }

    /// <summary>"The player or planeswalker it's attacking", while there is
    /// one: null once the planeswalker has left the battlefield, as the object
    /// that was attacked (CR 506.4c, 400.7).</summary>
    public object? Defender => DefenderGone ? null : Attacked is Cards.Permanent permanent
        ? permanent.IsPresentOnBattlefield && permanent.Ref == AttackedObject ? permanent : null
        : Attacked;
}

/// <summary>
/// CR 603.2, 603.7c, 608.2h — what one firing of a triggered ability was told by
/// the event it triggered on: "that player", "it", "that much". The condition
/// stamps it as it matches, each firing keeps its own, and the effect reads it
/// off the <see cref="ResolutionContext"/>. A card never holds it in a variable
/// of its own: a second event before the first firing resolves would overwrite
/// it. Another thing an event names is a member here, a setter on
/// <see cref="TriggeredAbility"/> and a property of the context:
/// <paramref name="CastSpell"/> is "that spell" of a cast (CR 603.3), the stack
/// object itself, read as last known once it has left (CR 608.2h). #5051
/// extends it to the other events that name a spell or ability.
/// </summary>
internal readonly record struct TriggerFiring(
    Player? Player, TriggeringObject? Object, int? Amount, TriggeringAttack? Attack = null, Stack.IStackObject? TargetingEntry = null, int? CastX = null,
    Player? PreviousMonarch = null, Spells.ISpell? CastSpell = null, IReadOnlyList<TriggeringObject>? Objects = null,
    bool TreasureManaSpent = false, ushort CastTypes = 0, int EncodedCastManaSpent = 0,
    bool? ObservedDepartureFact = null)
{
    internal TriggeringObject? DamageSource { get; init; }
    internal Players.Agents.BotChoiceCircle? ChoiceCircle { get; init; }
    // The complement of the total leaves 0 for no capture and fits the padding after TreasureManaSpent.
    internal int? CastManaSpent => EncodedCastManaSpent == 0 ? null : ~EncodedCastManaSpent;
}
