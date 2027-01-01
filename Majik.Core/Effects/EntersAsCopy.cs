using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>Whose permanents or cards a copy line names.</summary>
public enum CopyFrom
{
    /// <summary>"On the battlefield", "in a graveyard": anyone's.</summary>
    Anyone,
    /// <summary>"You control", "in your graveyard".</summary>
    You,
    /// <summary>"An opponent controls".</summary>
    Opponent,
}

/// <summary>
/// One kind of object a copy line names: "creature", "nonland permanent" (no
/// <paramref name="Type"/>), "Equipment" (a subtype), "Ally creature".
/// </summary>
public sealed record CopyKind(CardType? Type = null, CardSubtype? Subtype = null, bool Nonland = false)
{
    internal bool Matches(ICard card) =>
        (Type is not { } type || CurrentCharacteristics.HasType(card, type))
        && (Subtype is not { } subtype || CurrentCharacteristics.HasSubtype(card, subtype))
        && !(Nonland && CurrentCharacteristics.HasType(card, CardType.Land));
}

/// <summary>What a copy line lets its permanent copy.</summary>
/// <param name="Zone">The battlefield, or a graveyard.</param>
/// <param name="From">Whose.</param>
/// <param name="AnyOf">The kinds named ("artifact or creature"): one is enough.</param>
public sealed record CopySources(ZoneType Zone, CopyFrom From, IReadOnlyList<CopyKind> AnyOf)
{
    /// <summary>The minimum effective power of a creature on the battlefield, when specified.</summary>
    public int? MinimumPower { get; init; }

    public ObjectFilter? Filter { get; init; }

    internal bool AtMostManaSpent { get; init; }

    /// <summary>
    /// What <paramref name="controller"/> may choose now (CR 614.12, 707.5): the
    /// controller's own first, then the other players' in seat order.
    /// </summary>
    internal IReadOnlyList<Permanent> CandidatesFor(Player controller, ICard entering, int? manaSpent = null)
    {
        var others = controller.Game?.Players.Where(p => !ReferenceEquals(p, controller) && !p.HasLost) ?? [];
        IEnumerable<Player> players = From switch
        {
            CopyFrom.You => [controller],
            CopyFrom.Opponent => others,
            _ => new[] { controller }.Concat(others),
        };

        var scope = new LiveScope(null, controller, controller.Game?.Services.Effects);
        return players
            .SelectMany(p => p.Zones.GetZone(Zone).GetCards())
            .OfType<Permanent>()
            // CR 614.12a: the choice is made before the permanent enters, so a card entering from a graveyard is
            // still a card there and may be chosen. On the battlefield the entrant is not one of them yet.
            .Where(p => (Zone == ZoneType.Graveyard || p.IsPresentOnBattlefield && !ReferenceEquals(p, entering)) && AnyOf.Any(kind => kind.Matches(p))
                && (Filter is null || LiveDefinition.Matches(Filter, scope, p))
                && (MinimumPower is not { } power || p.GetEffectivePower() >= power)
                && (manaSpent is not { } limit || CurrentCharacteristics.ManaValue(p) <= limit))
            .ToList();
    }
}

/// <summary>
/// CR 614.5 — which "enter as a copy" ability an entry replacement is: the entrant, and the
/// printed name of the card whose text holds the line. A clone that copied nothing has that
/// line among its copiable values (CR 707.2), so a copy of it carries the replacement as a new
/// object. On the same entrant and from the same text it is the same ability, and it has had
/// its one opportunity with this event.
/// </summary>
internal sealed record CopyEntryAbility(ICard Entrant, string Origin)
{
    // #5825 — the one switch for the reading of CR 614.12. False: another clone's line, carried
    // to the entrant by what it copied, is offered once. True: one copy choice per entrant per
    // event. Decided false (architect, 2026-12-13): CR 616.1f, and 707.9e's Altered Ego example,
    // which applies "the replacement effect Altered Ego gains by copying Clone".
    private static readonly bool OneChoicePerEntrant = false;

    public string Origin { get; } = OneChoicePerEntrant ? "" : Origin;
}

/// <summary>A replacement that changes what an entering permanent is a copy of.</summary>
internal interface ICopyEntryReplacement : IReplacementEffect<ZoneMoveIntent>
{
    /// <summary>What "has had its opportunity" is tracked by, in place of the object's identity.</summary>
    CopyEntryAbility Ability { get; }
}

/// <summary>"You may have [this] enter [tapped] as a copy of …, except …" as data.</summary>
/// <param name="Sources">What may be copied.</param>
/// <param name="Except">The exceptions that are part of the copy (CR 707.9).</param>
/// <param name="EntersTapped">"Enter tapped as a copy".</param>
/// <param name="PlusOneCounterIfCreature">"It enters with an additional +1/+1
/// counter on it if it's a creature".</param>
/// <param name="LoyaltyCounterIfPlaneswalker">The same for a loyalty counter and
/// a planeswalker.</param>
public sealed record EntersAsCopy(
    CopySources Sources,
    CopyExceptions Except,
    bool EntersTapped = false,
    bool PlusOneCounterIfCreature = false,
    bool LoyaltyCounterIfPlaneswalker = false)
{
    /// <summary>Whether the effect that replaces the entrant's copiable values expires in cleanup (CR 514.2).</summary>
    public bool UntilEndOfTurn { get; init; }

    internal bool RequiresAttack { get; init; }
    internal Seq<EntryCounterDef> EntryCounters { get; init; }
    internal CounterType? CounterIfOwnDonor { get; init; }
    internal bool CopyDonorCounters { get; init; }

    internal bool HasEntryExtras => EntersTapped || PlusOneCounterIfCreature || LoyaltyCounterIfPlaneswalker
        || CounterIfOwnDonor is not null || CopyDonorCounters || EntryCounters.Count > 0;

    internal bool IsEnabled(Player controller) => !RequiresAttack
        || controller.Game?.Services.TurnState.CreaturesDeclaredAsAttackersBy(controller) > 0;

    internal static EntersAsCopy TemporaryCreature(string addedKeyword) =>
        new(new CopySources(ZoneType.Battlefield, CopyFrom.Anyone, [new CopyKind(CardType.Creature)]),
            new CopyExceptions(AddKeywords: [addedKeyword])) { UntilEndOfTurn = true };
}
