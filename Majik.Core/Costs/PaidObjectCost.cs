using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>CR 608.2h - what a cost paid with, at the instant before it moved.</summary>
public sealed record PaidObject(ObjectRef Object, PaidObjectView View)
{
    // CR 400.7j. The object created by the committed cost move, when recorded.
    internal ObjectRef? Result { get; init; }
    internal ZoneType? Destination { get; init; }
}

/// <summary>A paid component, indexed in the order of the action's cost parts.</summary>
public sealed record PaidObjectCost(int PartIndex, ObjectCostAction Action, ImmutableArray<PaidObject> Objects);

public sealed record PaidObjectView(
    string Name, ZoneType Zone, int ManaValue, int Power, int Toughness,
    ImmutableHashSet<CardType> Types, ImmutableHashSet<CardSubtype> Subtypes,
    ImmutableHashSet<CardSupertype> Supertypes, ImmutableHashSet<ManaColor> Colors)
{
    // CR 208.3, 604.3: off the battlefield a card's own defining ability still sets its power and toughness.
    internal static int PowerOf(Card card) => card is not Permanent p ? 0
        : p.IsPresentOnBattlefield ? p.GetEffectivePower()
        : p.OffBattlefieldPower ?? p.CardPowerAndToughness()?.Power ?? 0;

    internal static PaidObjectView Of(Card card)
    {
        var permanent = card.IsPresentOnBattlefield ? card as Permanent : null;
        return new(string.Join(" // ", CardNames.Of(card)), card.Zone, permanent?.GetEffectiveManaValue() ?? SpellManaValue.Of(card),
            PowerOf(card), permanent?.GetEffectiveToughness() ?? (card as Permanent)?.OffBattlefieldToughness
                ?? (card as Permanent)?.CardPowerAndToughness()?.Toughness ?? 0,
            CurrentCharacteristics.Types(card).ToImmutableHashSet(), CurrentCharacteristics.Subtypes(card).ToImmutableHashSet(),
            (permanent?.GetEffectiveSupertypes().AsEnumerable() ?? card.Supertypes).ToImmutableHashSet(),
            LiveRead.Colors(card).ToImmutableHashSet());
    }
}

/// <summary>A cost that records the objects it paid with, for the instructions that read them (CR 608.2h).</summary>
internal interface IRecordsPaidObjects
{
    ObjectCostAction PaidAction { get; }
    ImmutableArray<PaidObject> PaidObjects { get; }
}

internal interface IObjectSelectionCost : IRecordsPaidObjects
{
    ObjectCostSelection Selection { get; }
    new ImmutableArray<PaidObject> PaidObjects { get; }
    ObjectCostAction IRecordsPaidObjects.PaidAction => Selection.Action;
    ImmutableArray<PaidObject> IRecordsPaidObjects.PaidObjects => PaidObjects;
}
