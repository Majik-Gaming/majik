using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>A CR 605 read shared by live activation and the ordered payment projection.</summary>
/// <remarks><see cref="CouldProduce"/> reads what lands could produce (CR 106.7), which
/// ignores tapping and costs: during a payment only a permanent leaving changes it.</remarks>
internal enum ManaReadFrom { Battlefield, Graveyard, SourceCounters, FixedChoice, CouldProduce, GrantedTap }

[Flags]
internal enum PaymentReadInputs
{
    None = 0,
    Tapped = 1,
    UnspentMana = 2,
    Counters = 4,
    Life = 8,
    All = Tapped | UnspentMana | Counters | Life,
}

internal sealed class ManaRead<T>(ManaReadFrom from, Func<ManaPaymentState?, T> evaluate, Sublayer? through = null,
    bool basicLandTypesOnly = false, bool isNever = false, ObjectFilter? controlledPermanent = null,
    PaymentReadInputs inputs = PaymentReadInputs.None, bool readsStaticAbilityPresence = false,
    ViewSelector? boardSelection = null, CharacteristicSet characteristics = CharacteristicSet.None)
{
    internal ManaReadFrom From => from;
    internal Sublayer? Through => through;
    internal bool BasicLandTypesOnly => basicLandTypesOnly;
    internal bool IsNever => isNever;
    internal ObjectFilter? ControlledPermanent => controlledPermanent;
    internal PaymentReadInputs Inputs => inputs;
    internal bool ReadsStaticAbilityPresence => readsStaticAbilityPresence;
    internal ViewSelector? BoardSelection => boardSelection;
    internal CharacteristicSet Characteristics => characteristics;
    internal T Live() => evaluate(null);
    internal T In(ManaPaymentState state) => evaluate(state);
}

internal static class ManaRead
{
    private static Func<bool> NeverMatches() =>
        new ManaRead<bool>(ManaReadFrom.FixedChoice, static _ => false, isNever: true).Live;

    // The transition and ManaAbility already check declared player costs.
    // Use this for source checks the transition can account for, such as counters.
    private sealed record CostCondition(Func<bool> Check)
    {
        internal bool Live() => Check();
    }

    internal static Func<bool> Cost(Func<bool> check) => new CostCondition(check).Live;
    internal static bool IsCost(Func<bool>? check) => check is null || check.Target is CostCondition;

    /// <summary>Reads the controller's current permanents, excluding any that
    /// the payment prefix has removed. A mana output read must retain or lose
    /// units of each type as cards are removed, so the opening output bounds it
    /// (CR 601.2g, 605.3a). Set <paramref name="readsStaticAbilityPresence"/>
    /// only when the read uses which static abilities are present, independently
    /// of taps, counters and the controller's resources. A <paramref name="readOnly"/>
    /// filter describes every object and characteristic that the callback uses;
    /// the callback's result must stay fixed when that selected set stays fixed.</summary>
    internal static Func<T> Battlefield<T>(Permanent source, Func<IEnumerable<ICard>, T> evaluate,
        bool readsStaticAbilityPresence = false, ObjectFilter? readOnly = null) =>
        new ManaRead<T>(ManaReadFrom.Battlefield, state =>
        {
            // A preview of a card outside the battlefield uses its owner. In
            // play, read the current controller, including after a control change.
            var controller = source.Controller ?? (source.Zone == Zones.ZoneType.Battlefield ? null : source.Owner);
            var cards = controller?.Zones.Battlefield.GetCards() ?? [];
            return evaluate(state == null ? cards : cards.Where(c => !state.Unavailable.Contains(c)));
        }, readsStaticAbilityPresence: readsStaticAbilityPresence,
            boardSelection: readOnly is null ? null : ControlledSelection(readOnly)).Live;

    /// <summary>CR 109.5 — a read of "your graveyard": its controller's.
    /// <paramref name="evaluate"/> must not give more for fewer cards: the
    /// payment search takes what it gives now as the most it can give
    /// (<see cref="Payments.ManaPaymentState.CanShowMoreLater"/>).</summary>
    internal static Func<T> Graveyard<T>(Permanent source, Func<IEnumerable<ICard>, T> evaluate) =>
        new ManaRead<T>(ManaReadFrom.Graveyard, state =>
        {
            var cards = (source.Controller ?? source.Owner)?.Zones.Graveyard.GetCards() ?? [];
            return evaluate(state == null ? cards : cards.Where(c => !state.Unavailable.Contains(c)));
        }).Live;

    /// <summary>CR 106.7 — whether <paramref name="type"/> is among what the lands of
    /// <paramref name="scope"/> could produce for whoever controls <paramref name="source"/>
    /// now. A payment leaves out what it has already removed.</summary>
    internal static Func<bool> CouldProduce(Permanent source, Player owner, ReflectedLands scope, ManaTypes type)
    {
        Player Reader() => source.Controller ?? owner;
        return new ManaRead<bool>(ManaReadFrom.CouldProduce,
            state => source.Zone == Zones.ZoneType.Battlefield
                && ManaCouldProduce.Has(Reader(), scope, type, state?.Unavailable)).Live;
    }

    /// <summary>CR 106.5 — whether the lands of <paramref name="set"/> could produce nothing
    /// for whoever controls <paramref name="source"/> now: no color, or no type.</summary>
    internal static Func<bool> CouldProduceNothing(Permanent source, Player owner, ManaOutputSet.CouldProduce set)
    {
        var any = set.ColorsOnly ? ManaTypes.Colors : ManaTypes.Colors | ManaTypes.Colorless;
        Player Reader() => source.Controller ?? owner;
        return new ManaRead<bool>(ManaReadFrom.CouldProduce,
            state => source.Zone == Zones.ZoneType.Battlefield
                && !ManaCouldProduce.Has(Reader(), set.Lands, any, state?.Unavailable)).Live;
    }

    internal static Func<bool> ControlsSubtype(Permanent source, params CardSubtype[] types)
    {
        if (types.Length == 0) return NeverMatches();
        var filter = ObjectFilter.Is(types[0]);
        for (var i = 1; i < types.Length; i++) filter |= ObjectFilter.Is(types[i]);
        return Controls(source, filter, Sublayer.Type, needsBoardFacts: false,
            basicLandTypesOnly: types.All(BasicLandManaColors.IsBasicLandSubtype));
    }

    internal static Func<bool> Controls(Permanent source, ObjectFilter filter) =>
        Controls(source, filter, Through(filter.Reads), needsBoardFacts: true);

    private static Sublayer Through(CharacteristicSet reads) =>
        (reads & (CharacteristicSet.Power | CharacteristicSet.Toughness)) != 0 ? Sublayer.PtSwitch
        : (reads & CharacteristicSet.Abilities) != 0 ? Sublayer.Abilities
        : (reads & CharacteristicSet.Colors) != 0 ? Sublayer.Color
        : (reads & (CharacteristicSet.Types | CharacteristicSet.Subtypes | CharacteristicSet.Supertypes)) != 0 ? Sublayer.Type
        : (reads & CharacteristicSet.Name) != 0 ? Sublayer.Text : Sublayer.Control;

    /// <summary>CR 605.3a, 613.1f. A preceding mana activation can take away the source of a grant
    /// or change whether its bearer receives it. The live permission check already sees the bearer's actual ability.</summary>
    internal static Func<bool> GrantedTap(Permanent granter, Permanent bearer, AbilityDef granted, ObjectFilter affected) =>
        new ManaRead<bool>(ManaReadFrom.GrantedTap, state =>
        {
            if (granter.Zone != ZoneType.Battlefield) return false;
            if (state is null) return true;
            if (state.IsUnavailable(granter)) return false;
            if (state.CharacteristicView(Sublayer.Abilities, needsBoardFacts: true) is not { } projected) return true;
            return projected.IsKnown(bearer.Ref, CharacteristicSet.Controller | CharacteristicSet.Types)
                && projected.AbilityIsKnown(bearer.Ref, ManaCharacteristics.AbilityUncertainty.NonKeyword)
                && projected.View.TryGet(bearer.Ref, out var row) && row.Controller == state.Payer.Ref
                && row.Abilities.Any(instance => instance.IsGranted && ReferenceEquals(instance.Def, granted))
                && SummoningSicknessTapGate.CanTapForAbility(bearer, row,
                    projected.AbilityIsKnown(bearer.Ref, ManaCharacteristics.AbilityUncertainty.Haste));
        }, Sublayer.Abilities, inputs: InputsOf(affected),
            characteristics: affected.Reads | CharacteristicSet.Controller | CharacteristicSet.Types).Live;

    private static Func<bool> Controls(Permanent source, ObjectFilter filter, Sublayer through, bool needsBoardFacts,
        bool basicLandTypesOnly = false)
    {
        if (!LiveDefinition.SupportsActivationCondition(filter)) return NeverMatches();

        return new ManaRead<bool>(ManaReadFrom.Battlefield, state =>
        {
            var controller = source.Controller ?? (source.Zone == ZoneType.Battlefield ? null : source.Owner);
            if (controller is null) return false;
            if (state is not null)
            {
                if (state.CharacteristicView(through, needsBoardFacts, intrinsicLandManaOnly: basicLandTypesOnly) is { } projected)
                {
                    var view = projected.View;
                    if (!view.TryGet(source.Ref, out var bearer)) return false;
                    var uncertain = !projected.IsKnown(source.Ref, CharacteristicSet.Controller);
                    if (!uncertain)
                    {
                        if (bearer.Controller != state.Payer.Ref) return false;
                        var scope = new EffectScope(view, source.Ref, bearer.Controller);
                        foreach (var index in view.Board.IndexesIn(ZoneType.Battlefield))
                        {
                            var known = projected.IsKnown(index, CharacteristicSet.Controller);
                            if (known && view.Row(index).Controller != scope.You) continue;
                            var matches = projected.Matches(filter, scope, index);
                            if (known && matches == true) return true;
                            uncertain |= matches is null || !known && matches == true;
                        }
                    }
                    // The proof can know that an unprojected callback or grant
                    // still gives its opening value. Use the same proof when
                    // checking a proposed or named plan against its prefix.
                    if (!uncertain || !state.KeepsControlledRead(source, filter)) return false;
                }
            }

            var live = new LiveScope(source, controller, source.ActiveEffects);
            foreach (var card in controller.Zones.Battlefield.CardsView)
                if (card is Card candidate && state?.Unavailable.Contains(card) != true && LiveDefinition.Matches(filter, live, candidate))
                    return true;
            return false;
        }, through, basicLandTypesOnly, controlledPermanent: filter, inputs: InputsOf(filter),
            boardSelection: ControlledSelection(filter), characteristics: filter.Reads | CharacteristicSet.Controller).Live;
    }

    private static ViewSelector ControlledSelection(ObjectFilter filter) =>
        (ViewSelector)Selector.Permanents(filter & ObjectFilter.YouControl);

    // These facts are part of the position rather than the characteristic rows.
    internal static PaymentReadInputs InputsOf(ObjectFilter filter) => filter switch
    {
        ObjectFilter.IsTappedNow => PaymentReadInputs.Tapped,
        ObjectFilter.UnspentManaBelow => PaymentReadInputs.UnspentMana,
        ObjectFilter.WithCounters or ObjectFilter.SourceCounters => PaymentReadInputs.Counters,
        ObjectFilter.LiveOnly => PaymentReadInputs.All,
        ObjectFilter.And(var first, var second) => InputsOf(first) | InputsOf(second),
        ObjectFilter.Or(var first, var second) => InputsOf(first) | InputsOf(second),
        ObjectFilter.Not(var inner) => InputsOf(inner),
        ObjectFilter.WithAttached(var attachment) => InputsOf(attachment),
        ObjectFilter.YouControlOne(var matching) => InputsOf(matching),
        ObjectFilter.YouControlSeveral(_, var matching) => InputsOf(matching),
        ObjectFilter.AnyOnTheBattlefield(var matching) => InputsOf(matching),
        ObjectFilter.ReadAs(_, var inner) => InputsOf(inner),
        _ => PaymentReadInputs.None,
    };

    internal static Func<T> Counters<T>(Permanent source, CounterType kind, Func<int, T> evaluate) =>
        new ManaRead<T>(ManaReadFrom.SourceCounters, state => evaluate(source.Counters.Count(kind)
            + (state?.CounterChanges.GetValueOrDefault((source, kind)) ?? 0))).Live;

    internal static Func<T> FixedChoice<T>(Func<T> choice) =>
        new ManaRead<T>(ManaReadFrom.FixedChoice, _ => choice()).Live;
}
