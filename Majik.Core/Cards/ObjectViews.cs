using Majik.Core.Abilities;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// CR 608.2h — one object as an effect that asks about it sees it: the object
/// itself while it still exists, otherwise its last known information
/// (<see cref="ObjectSnapshot"/>). Resolve one from an <see cref="ObjectRef"/>
/// with <see cref="Majik.Core.Game.Game.CurrentOrLastKnown"/>.
/// </summary>
public interface IObjectView
{
    /// <summary>Its status as a permanent: counters, damage, attachments,
    /// imprinted cards, the costs paid for it. Empty for an object that is not
    /// on the battlefield and never was.</summary>
    PermanentState Status { get; }

    /// <summary>Its power; as it last existed on the battlefield once it has
    /// left.</summary>
    int Power { get; }

    /// <summary>Toughness companion to <see cref="Power"/>.</summary>
    int Toughness { get; }

    /// <summary>CR 400.7d — how the spell was cast that the object is, or came
    /// from.</summary>
    internal CastStamps Cast { get; }

    /// <summary>CR 614.12 — what was chosen as it entered.</summary>
    internal ChoiceSlots Choices { get; }
}

/// <summary>
/// CR 603.10a / 608.2h — an object as it last existed on the battlefield or the
/// stack, taken by the move that ended it and kept by the game under its
/// <see cref="ObjectRef"/> (<see cref="Majik.Core.Game.Game.LastKnown"/>). The
/// card's later moves do not change it.
/// </summary>
public sealed class ObjectSnapshot : IObjectView
{
    private readonly Card _card;
    private readonly CastStamps _cast;
    private readonly ChoiceSlots _choices;

    internal ObjectSnapshot(ObjectRef reference, Card card, ZoneType zone, ZoneType to, PermanentState? status,
        CastStamps? cast, ChoiceSlots? choices, Players.Player? controller, Effects.CopyEffects.Snapshot? copiable,
        ObjectNames names, Effects.DamageKeywords damageKeywords, Effects.DamageSourceCharacteristics? damageCharacteristics,
        Card.StackPowerSnapshot? castSpell)
    {
        Ref = reference;
        Controller = controller;
        Copiable = copiable;
        Names = names;
        DamageKeywords = damageKeywords;
        DamageCharacteristics = damageCharacteristics;
        _castSpell = castSpell;
        _card = card;
        Zone = zone;
        MovedTo = to;
        Status = status ?? new PermanentState(owner: null);
        _cast = cast ?? new CastStamps();
        _choices = choices ?? new ChoiceSlots();
    }

    /// <summary>The object this is the information of.</summary>
    public ObjectRef Ref { get; }

    /// <summary>The zone it was in: the battlefield or the stack.</summary>
    public ZoneType Zone { get; }

    internal ZoneType MovedTo { get; }

    public PermanentState Status { get; }

    /// <summary>CR 603.10a — who controlled it as it left the battlefield
    /// (or the stack), before the move gave it back to its owner.</summary>
    internal Players.Player? Controller { get; }

    internal Effects.CopyEffects.Snapshot? Copiable { get; }

    /// <summary>CR 608.2h. The names of this object immediately before it left its zone.</summary>
    internal ObjectNames Names { get; }

    internal Effects.DamageKeywords DamageKeywords { get; }
    internal Effects.DamageSourceCharacteristics? DamageCharacteristics { get; }

    private readonly Card.StackPowerSnapshot? _castSpell;

    /// <summary>CR 608.2h. Power as a spell on the stack, captured for a firing that reads it.</summary>
    internal int? CastSpellPower => _castSpell?.Power;

    /// <summary>CR 608.2h. Colors as a spell on the stack, captured with its power.</summary>
    internal System.Collections.Immutable.ImmutableHashSet<Majik.Core.ValueObjects.ManaColor>? CastSpellColors => _castSpell?.Colors;

    /// <summary>Whether this snapshot is of a permanent as it last existed (CR 110.1, 608.2h).</summary>
    internal bool WasPermanent => Zone == ZoneType.Battlefield;

    public int Power => Status.Power ?? (WasPermanent ? 0 : CurrentObjectView.PowerOf(_card));

    public int Toughness => Status.Toughness ?? (WasPermanent ? 0 : CurrentObjectView.ToughnessOf(_card));

    internal ObjectSnapshot WithDestination(ZoneType destination) =>
        new(Ref, _card, Zone, destination, Status, _cast, _choices, Controller, Copiable, Names,
            DamageKeywords, DamageCharacteristics, _castSpell);

    CastStamps IObjectView.Cast => _cast;

    ChoiceSlots IObjectView.Choices => _choices;

    /// <summary>The same record for a simulated copy of the game, its cards
    /// those of the copy. It is of the copy of the object this one is of: for a
    /// face-down permanent that left the battlefield, the face-down object
    /// (CR 708.9: a 2/2 with no name), not the card it represented.</summary>
    internal ObjectSnapshot CopyFor(
        Func<Card, Card> copyOf, IReadOnlyDictionary<Players.Player, Players.Player> players, Simulation.SimRebinder rebinder)
    {
        var card = copyOf(_card);
        var status = Status.CopyFor(card as Permanent);
        status.RelinkFrom(Status, copyOf, players);
        var choices = _choices.Copy();
        if (choices.Player is { } chosen && players.TryGetValue(chosen, out var cloned)) choices.Player = cloned;
        return new ObjectSnapshot(Ref, card, Zone, MovedTo, status, _cast.Copy(), choices,
            Controller is { } was && players.TryGetValue(was, out var copied) ? copied : null,
            (Effects.CopyEffects.Snapshot?)rebinder.Rebind(Copiable), Names, DamageKeywords, DamageCharacteristics, _castSpell);
    }
}

/// <summary>The object a card is now.</summary>
internal sealed class CurrentObjectView(Card card) : IObjectView
{
    public PermanentState Status => card is Permanent p ? p.LiveState : new PermanentState(owner: null);

    public int Power => PowerOf(card);

    public int Toughness => ToughnessOf(card);

    CastStamps IObjectView.Cast => card.CastOfThisObject;

    ChoiceSlots IObjectView.Choices => card.ChoicesMade ?? new ChoiceSlots();

    internal static int PowerOf(Card card) => card is Permanent p ? p.GetEffectivePower() : 0;

    internal static int ToughnessOf(Card card) => card is Permanent p ? p.GetEffectiveToughness() : 0;
}

/// <summary>
/// What a caller that names no object reads (an effect run outside any stack
/// object): the card while it is where such information lives, otherwise the
/// object that left there last.
/// </summary>
internal sealed class UnnamedObjectView(Card card) : IObjectView
{
    private ObjectSnapshot? Permanent =>
        (card as Permanent)?.PhaseOutSnapshot
        ?? (card.IsPresentOnBattlefield ? null : card.Memory?.LatestPermanent(card.Ref.CardId));

    public PermanentState Status => Permanent?.Status ?? new CurrentObjectView(card).Status;

    public int Power => Permanent?.Power ?? CurrentObjectView.PowerOf(card);

    public int Toughness => Permanent?.Toughness ?? CurrentObjectView.ToughnessOf(card);

    CastStamps IObjectView.Cast =>
        ((card as Permanent)?.PhaseOutSnapshot as IObjectView)?.Cast
        ?? (card.Zone == ZoneType.Stack || card.IsPresentOnBattlefield
            ? null
            : (card.Memory?.LatestCast(card.Ref.CardId) as IObjectView)?.Cast)
        ?? card.CastOfThisObject;

    ChoiceSlots IObjectView.Choices =>
        (Permanent as IObjectView)?.Choices ?? card.ChoicesMade ?? new ChoiceSlots();
}

internal static class ObjectViews
{
    // CR 608.2h, 702.26b. Live references use the frozen information only during absence.
    internal static ObjectSnapshot? LastSeen(Card card, ObjectRef reference) =>
        reference == card.Ref ? (card as Permanent)?.PhaseOutSnapshot : card.Memory?.Of(reference);

    // CR 400.7d, 608.2h. Read only the named object, including after it has left or returned.
    internal static Guid? CasterOf(Card card, ObjectRef? source) =>
        source is not { } named || named.CardId != card.Ref.CardId ? null
        : LastSeen(card, named) is IObjectView departed ? departed.Cast.CasterSeatId
        : named == card.Ref ? card.CasterSeatId : null;

    // CR 701.44c, 701.50b, 608.2h. The permanent acts even after departure. Its ability's
    // controller and the controller of another incarnation are both irrelevant.
    internal static Players.Player? BattlefieldController(Card card, ObjectRef subject) =>
        TrackedObject.OnBattlefield(card, subject) is { } live ? live.Controller
            : LastSeen(card, subject) is { Zone: ZoneType.Battlefield } departed ? departed.Controller : null;

    /// <summary>
    /// CR 608.2h / 113.7a — <paramref name="card"/> as the object
    /// <paramref name="reference"/> names: the card while it is still that
    /// object, otherwise that object's last known information, however many
    /// times the card has moved since. A null reference, or one to another card,
    /// names no object of this card.
    /// </summary>
    public static IObjectView Of(Card card, ObjectRef? reference)
    {
        if (reference is not { } named || named.CardId != card.Ref.CardId) return new UnnamedObjectView(card);
        return LastSeen(card, named) is { } gone ? gone : new CurrentObjectView(card);
    }

    // Rules 208.3, 608.2h. A missing P/T cannot win a comparison, on a
    // current permanent or in the last known information for a named object.
    internal static (int? Power, int? Toughness) CreatureBodyOf(Card card, ObjectRef? reference)
    {
        if (reference is { } named && named.CardId == card.Ref.CardId && LastSeen(card, named) is { } snapshot)
            return (snapshot.Status.Power, snapshot.Status.Toughness);
        return card is Permanent permanent ? permanent.CurrentCreatureBody() : (null, null);
    }

    // CR 608.2h: only the entrant's current battlefield object or its exact departure can supply its body.
    internal static (int? Power, int? Toughness) EntrantBodyOf(TriggeringObject entrant) =>
        EntrantBodyOf(entrant.Card, entrant.Object);

    internal static (int? Power, int? Toughness) EntrantBodyOf(Card card, ObjectRef original)
    {
        if (TrackedObject.OnBattlefield(card, original) is { } permanent)
            return permanent.CurrentCreatureBody();
        return LastSeen(card, original) is { Zone: ZoneType.Battlefield } last
            ? (last.Status.Power, last.Status.Toughness)
            : default;
    }

    /// <summary>"if at least N mana of a colour was spent to cast it".</summary>
    public static bool SpentAtLeast(this IObjectView view, ManaColor color, int count) =>
        view.Cast.PendingCastColorCounts is { } ledger && ledger.TryGetValue(color, out var spent) && spent >= count;
}
