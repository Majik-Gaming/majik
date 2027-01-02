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
    PaymentReadInputs inputs = PaymentReadInputs.None,
    ViewSelector? boardSelection = null, CharacteristicSet characteristics = CharacteristicSet.None,
    int controlledMinimum = 1, TapGrant? tapGrant = null, Func<ManaPaymentState, bool?>? decide = null)
{
    /// <summary>The grant a <see cref="ManaReadFrom.GrantedTap"/> read checks; null for every other read.</summary>
    internal TapGrant? Grant => tapGrant;
    internal ManaReadFrom From => from;
    internal Sublayer? Through => through;
    internal bool BasicLandTypesOnly => basicLandTypesOnly;
    internal bool IsNever => isNever;
    internal ObjectFilter? ControlledPermanent => controlledPermanent;
    internal int ControlledMinimum => controlledMinimum;
    internal bool ReadsRecentEntry { get; init; }
    internal PaymentReadInputs Inputs => inputs;
    internal ViewSelector? BoardSelection => boardSelection;
    internal CharacteristicSet Characteristics => characteristics;
    internal T Live() => evaluate(null);
    internal T In(ManaPaymentState state) => evaluate(state);

    /// <summary>A condition's answer in <paramref name="state"/>, or null when the board can't be projected that far.
    /// <see cref="In"/> then says false.</summary>
    internal bool? Decide(ManaPaymentState state) => decide is null ? evaluate(state) is true : decide(state);
}

/// <summary>Which grant gave a tap mana ability: the permanent with the static ability, and the definition
/// its bearers have. Two abilities with equal values are alike in all the grant can tell.</summary>
internal readonly record struct TapGrant(Permanent Granter, AbilityDef Granted);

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
    /// (CR 601.2g, 605.3a). A <paramref name="readOnly"/>
    /// filter describes every object and characteristic that the callback uses;
    /// the callback's result must stay fixed when that selected set stays fixed.</summary>
    internal static Func<T> Battlefield<T>(Permanent source, Func<IEnumerable<ICard>, T> evaluate,
        ObjectFilter? readOnly = null) =>
        new ManaRead<T>(ManaReadFrom.Battlefield, state =>
        {
            // A preview of a card outside the battlefield uses its owner. In
            // play, read the current controller, including after a control change.
            var controller = source.Controller ?? (source.IsPresentOnBattlefield ? null : source.Owner);
            var cards = controller?.Zones.Battlefield.GetCards() ?? [];
            return evaluate(state == null ? cards : cards.Where(c => !state.Unavailable.Contains(c)));
        }, boardSelection: readOnly is null ? null : ControlledSelection(readOnly)).Live;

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
            state => source.IsPresentOnBattlefield
                && ManaCouldProduce.Has(Reader(), scope, type, state?.Unavailable)).Live;
    }

    /// <summary>CR 106.5 — whether the lands of <paramref name="set"/> could produce nothing
    /// for whoever controls <paramref name="source"/> now: no color, or no type.</summary>
    internal static Func<bool> CouldProduceNothing(Permanent source, Player owner, ManaOutputSet.CouldProduce set)
    {
        var any = set.ColorsOnly ? ManaTypes.Colors : ManaTypes.Colors | ManaTypes.Colorless;
        Player Reader() => source.Controller ?? owner;
        return new ManaRead<bool>(ManaReadFrom.CouldProduce,
            state => source.IsPresentOnBattlefield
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

    /// <summary>CR 602.5b. Whether the source's controller controls at least
    /// <paramref name="minimum"/> permanents that match <paramref name="filter"/>.</summary>
    internal static Func<bool> Controls(Permanent source, ObjectFilter filter, int minimum = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimum, 1);
        // With no type or control effect in play, a payment changes a land count
        // only by removing a permanent, which the live loop sees without a board.
        var reads = filter.Reads;
        return Controls(source, filter, Through(reads), needsBoardFacts: !ReadsOnlyLandTypes(filter),
            basicLandTypesOnly: (reads & CharacteristicSet.Subtypes) != 0 && ReadsOnlyLandTypes(filter, basicOnly: true),
            minimum: minimum);
    }

    internal static bool ReadsOnlyLandTypes(ObjectFilter filter, bool basicOnly = false) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Land } => true,
        ObjectFilter.HasCardSubtype(var subtype) => basicOnly
            ? BasicLandManaColors.IsBasicLandSubtype(subtype)
            : LandSubtypes.All.Contains(subtype),
        ObjectFilter.Or(var first, var second) => ReadsOnlyLandTypes(first, basicOnly) && ReadsOnlyLandTypes(second, basicOnly),
        ObjectFilter.And(var first, var second) => ReadsOnlyLandTypes(first, basicOnly) && ReadsOnlyLandTypes(second, basicOnly),
        _ => false,
    };

    // CR 602.5, 605.3a. Earlier mana payments can remove a land, but cannot create a new entry this turn.
    internal static Func<bool> RecentEntry(Permanent source, ConditionDef.SourceEnteredThisTurn entry,
        ConditionDef.YouControl? control = null)
    {
        if (control is null)
            return new ManaRead<bool>(ManaReadFrom.FixedChoice, state => Entered(state)) { ReadsRecentEntry = true }.Live;

        var other = (ManaRead<bool>)Controls(source, control.Filter).Target!;
        return new ManaRead<bool>(ManaReadFrom.Battlefield, state => Either(state) == true,
            other.Through, controlledPermanent: other.ControlledPermanent, inputs: other.Inputs,
            boardSelection: other.BoardSelection, characteristics: other.Characteristics, decide: Either)
        { ReadsRecentEntry = true }.Live;

        bool Entered(ManaPaymentState? state) => state?.IsUnavailable(source) != true
            && (source.Controller ?? source.Owner) is { } controller && entry.Holds(source, controller);

        bool? Either(ManaPaymentState? state) => Entered(state)
            ? true : state is null ? other.Live() : other.Decide(state);
    }

    internal static Sublayer Through(CharacteristicSet reads) =>
        (reads & (CharacteristicSet.Power | CharacteristicSet.Toughness)) != 0 ? Sublayer.PtSwitch
        : (reads & CharacteristicSet.Abilities) != 0 ? Sublayer.Abilities
        : (reads & CharacteristicSet.Colors) != 0 ? Sublayer.Color
        : (reads & (CharacteristicSet.Types | CharacteristicSet.Subtypes | CharacteristicSet.Supertypes)) != 0 ? Sublayer.Type
        : (reads & CharacteristicSet.Name) != 0 ? Sublayer.Text : Sublayer.Control;

    /// <summary>CR 605.3a, 613.1f. A preceding mana activation can take away the source of a grant
    /// or change whether its bearer receives it. The live permission check already sees the bearer's actual ability.</summary>
    internal static Func<bool> GrantedTap(Permanent granter, Permanent bearer, AbilityDef granted, ObjectFilter affected)
    {
        return new ManaRead<bool>(ManaReadFrom.GrantedTap, state => Read(state) == true,
            Sublayer.Abilities, inputs: InputsOf(affected),
            characteristics: affected.Reads | CharacteristicSet.Controller | CharacteristicSet.Types,
            tapGrant: new TapGrant(granter, granted), decide: Read).Live;

        bool? Read(ManaPaymentState? state)
        {
            if (!granter.IsPresentOnBattlefield) return false;
            if (state is null) return true;
            if (state.IsUnavailable(granter)) return false;
            if (state.CharacteristicView(Sublayer.Abilities, needsBoardFacts: true) is not { } projected) return true;
            if (!projected.View.TryGet(bearer.Ref, out var row)) return false;
            if (!projected.IsKnown(bearer.Ref, CharacteristicSet.Controller | CharacteristicSet.Types)
                || !projected.AbilityIsKnown(bearer.Ref, ManaCharacteristics.AbilityUncertainty.NonKeyword)) return null;
            if (row.Controller != state.Payer.Ref
                || !row.Abilities.Any(instance => instance.IsGranted && ReferenceEquals(instance.Def, granted))) return false;
            var hasteKnown = projected.AbilityIsKnown(bearer.Ref, ManaCharacteristics.AbilityUncertainty.Haste);
            return SummoningSicknessTapGate.CanTapForAbility(bearer, row, hasteKnown) ? true : hasteKnown ? false : null;
        }
    }

    private static Func<bool> Controls(Permanent source, ObjectFilter filter, Sublayer through, bool needsBoardFacts,
        bool basicLandTypesOnly = false, int minimum = 1)
    {
        if (!LiveDefinition.SupportsActivationCondition(filter)) return NeverMatches();

        return new ManaRead<bool>(ManaReadFrom.Battlefield, state => Read(state) == true,
            through, basicLandTypesOnly, controlledPermanent: filter, inputs: InputsOf(filter),
            boardSelection: ControlledSelection(filter), characteristics: filter.Reads | CharacteristicSet.Controller,
            controlledMinimum: minimum, decide: Read).Live;

        bool? Read(ManaPaymentState? state)
        {
            var controller = source.Controller ?? (source.IsPresentOnBattlefield ? null : source.Owner);
            return controller is null ? false
                : ReadControlledPermanents(source, filter, controller, through, needsBoardFacts, state,
                    beforeActivation: true, basicLandTypesOnly, minimum);
        }
    }

    internal static bool? ReadControlledPermanents(Permanent source, ObjectFilter filter, Player controller,
        Sublayer through, bool needsBoardFacts, ManaPaymentState? state, bool beforeActivation, bool basicLandTypesOnly = false,
        int minimum = 1)
    {
        if (state?.CharacteristicView(through, needsBoardFacts, intrinsicLandManaOnly: basicLandTypesOnly) is { } projected)
        {
            var view = projected.View;
            var bearerKnown = !beforeActivation || projected.IsKnown(source.Ref, CharacteristicSet.Controller);
            if (beforeActivation && (!view.TryGet(source.Ref, out var bearer)
                || bearerKnown && bearer.Controller != state.Payer.Ref))
                return false;

            var uncertain = !bearerKnown;
            if (bearerKnown)
            {
                var scope = new EffectScope(view, source.Ref, state.Payer.Ref);
                var matched = 0;
                var possible = 0;
                foreach (var index in view.Board.IndexesIn(ZoneType.Battlefield))
                {
                    var known = projected.IsKnown(index, CharacteristicSet.Controller);
                    if (known && view.Row(index).Controller != scope.You) continue;
                    var matches = projected.Matches(filter, scope, index);
                    if (known && matches == true)
                    {
                        if (++matched == minimum) return true;
                    }
                    else if (matches != false) possible++;
                }
                uncertain = matched + possible >= minimum;
            }

            if (!uncertain) return false;
            // CR 613. A pre-cost condition can keep its live value through a
            // proved prefix. Unknown post-cost amounts retain their guarantee.
            if (!beforeActivation || controller.Ref != state.Payer.Ref || !state.KeepsControlledRead(source, filter))
                return null;
        }

        var live = new LiveScope(source, controller, source.ActiveEffects);
        var remaining = minimum;
        foreach (var card in controller.Zones.Battlefield.CardsView)
            if (card is Card candidate && state?.Unavailable.Contains(card) != true && LiveDefinition.Matches(filter, live, candidate)
                && --remaining == 0)
                return true;
        return false;
    }

    internal static ViewSelector ControlledSelection(ObjectFilter filter) =>
        (ViewSelector)Selector.Permanents(filter & ObjectFilter.YouControl);

    /// <summary>CR 109.5, 608.2h. A single permanent can witness both terms. The projected read is unknown
    /// only if neither term is ruled out and a term lacks a known witness.</summary>
    internal static bool? ReadBothControlled(Permanent source, ObjectFilter first, ObjectFilter second,
        Player controller, ManaPaymentState? state, Sublayer through, bool needsBoardFacts)
    {
        var foundFirst = false;
        var foundSecond = false;
        if (state?.CharacteristicView(through, needsBoardFacts) is { } projected)
        {
            var view = projected.View;
            var scope = new EffectScope(view, source.Ref, state.Payer.Ref);
            var possibleFirst = false;
            var possibleSecond = false;
            foreach (var index in view.Board.IndexesIn(ZoneType.Battlefield))
            {
                var controllerKnown = projected.IsKnown(index, CharacteristicSet.Controller);
                if (controllerKnown && view.Row(index).Controller != scope.You) continue;
                if (!foundFirst)
                {
                    var matches = projected.Matches(first, scope, index);
                    foundFirst = controllerKnown && matches == true;
                    possibleFirst |= matches != false;
                }
                if (!foundSecond)
                {
                    var matches = projected.Matches(second, scope, index);
                    foundSecond = controllerKnown && matches == true;
                    possibleSecond |= matches != false;
                }
                if (foundFirst && foundSecond) return true;
            }
            return possibleFirst && possibleSecond ? null : false;
        }

        var live = new LiveScope(source, controller, source.ActiveEffects);
        foreach (var card in controller.Zones.Battlefield.CardsView)
        {
            if (card is not Card candidate || state?.Unavailable.Contains(card) == true) continue;
            if (!foundFirst) foundFirst = LiveDefinition.Matches(first, live, candidate);
            if (!foundSecond) foundSecond = LiveDefinition.Matches(second, live, candidate);
            if (foundFirst && foundSecond) return true;
        }
        return false;
    }

    // These facts are part of the position rather than the characteristic rows.
    internal static PaymentReadInputs InputsOf(ObjectFilter filter) => filter switch
    {
        // CR 702.179a,d and 605.1b, 605.4a. The state-based action and the
        // speed trigger cannot run inside a payment. That trigger is not a mana ability.
        ObjectFilter.YouAreAtMaxSpeed => PaymentReadInputs.None,
        ObjectFilter.IsTappedNow => PaymentReadInputs.Tapped,
        ObjectFilter.UnspentManaBelow => PaymentReadInputs.UnspentMana,
        ObjectFilter.WithCounters or ObjectFilter.SourceCounters or ObjectFilter.IsModified => PaymentReadInputs.Counters,
        ObjectFilter.PlayerCount { Condition.Measure: ConditionDef.CountMeasure.Life } => PaymentReadInputs.Life,
        ObjectFilter.PlayerCount or ObjectFilter.TurnCountAtLeast { CanProject: false }
            or ObjectFilter.TurnCountAtLeast { Count.Fact: QuantityDef.TurnFact.CardsDrawn }
            or ObjectFilter.LiveOnly => PaymentReadInputs.All,
        // CR 208.4b, 613.4a-b: a base-size writer can depend on any fact a mana payment changes.
        ObjectFilter.BaseSize => PaymentReadInputs.All,
        ObjectFilter.And(var first, var second) => InputsOf(first) | InputsOf(second),
        ObjectFilter.Or(var first, var second) => InputsOf(first) | InputsOf(second),
        ObjectFilter.Not(var inner) => InputsOf(inner),
        ObjectFilter.WithAttached(var attachment) => InputsOf(attachment),
        ObjectFilter.AttachedToMatching(var host) => InputsOf(host),
        ObjectFilter.SourceMatches(var condition) => InputsOf(condition),
        ObjectFilter.ExiledWithIt(var card) => InputsOf(card),
        ObjectFilter.YouControlOne(var matching) => InputsOf(matching),
        ObjectFilter.YouControlSeveral(_, var matching) => InputsOf(matching),
        ObjectFilter.AnyOnTheBattlefield(var matching) => InputsOf(matching),
        ObjectFilter.DeclarationBattlefieldCount(var matching, _) => InputsOf(matching),
        ObjectFilter.ReadAs(_, var inner) => InputsOf(inner),
        ObjectFilter.ReadAsController(var condition) => InputsOf(condition),
        ObjectFilter.GraveyardQuantity count => InputsOf(count.Condition.Cards.Filter),
        _ => PaymentReadInputs.None,
    };

    internal static Func<T> Counters<T>(Permanent source, CounterType kind, Func<int, T> evaluate) =>
        new ManaRead<T>(ManaReadFrom.SourceCounters, state => evaluate(source.Counters.Count(kind)
            + (state?.CounterChanges.GetValueOrDefault((source, kind)) ?? 0))).Live;

    internal static void ValidateTapCount(QuantityDef amount)
    {
        if (amount is not QuantityDef.OpponentsAttackedThisTurn && GreatestControlledCommanderValue(amount) is null
            && GreatestEntrantPower(amount) is null && BattlefieldCount(amount) is null)
            throw new InvalidOperationException("Counted tap mana requires a supported quantity that is stable during payment or has a projected read.");
    }

    /// <summary>The permanents <paramref name="amount"/> counts, or null when it is no count of the battlefield.</summary>
    internal static ZoneSelector? BattlefieldCount(QuantityDef amount) =>
        amount is QuantityDef.InView { Expression: Quantity.CountOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } group } }
            ? group : null;

    internal static CountedTapAmount CountedTapOutput(Permanent source, QuantityDef amount, ManaColor type)
    {
        if (((Quantity?)GreatestControlledCommanderValue(amount) ?? GreatestEntrantPower(amount)) is { } greatest)
            return new(null, greatest, type);

        if (BattlefieldCount(amount) is { } group)
        {
            // CR 605.3b, 608.2h: counted as the ability resolves, after its costs. A payment that sacrifices or taps one of
            // the counted permanents first sees what is left.
            var read = new ManaRead<ManaCost>(ManaReadFrom.Battlefield, state => Counted(source, group, type, state),
                boardSelection: (ViewSelector)Selector.Permanents(group.Filter), inputs: InputsOf(group.Filter));
            return new(_ => read.Live(), null, type, read.Live);
        }

        // CR 508.6, 800.4i, 605.3b. Payment neither declares attackers nor erases earlier attacks.
        var last = ManaCost.Zero;
        return new(Read, null, type);

        ManaCost Read(Player controller)
        {
            var count = amount.For(controller);
            var cached = last;
            if (cached.TotalValue == count) return cached;
            return last = count == 0 ? ManaCost.Zero : ManaCost.OfType(type, count);
        }
    }

    private static ManaCost Counted(Permanent source, ZoneSelector group, ManaColor type, ManaPaymentState? after)
    {
        // A preview of a card outside the battlefield uses its owner (CR 109.5: on it, "you" is its controller).
        var you = source.Controller ?? source.Owner;
        if (you is null) return ManaCost.Zero;
        var scope = new LiveScope(source, you, source.ActiveEffects);
        var count = 0;
        foreach (var player in scope.Players)
            foreach (var card in player.Zones.Battlefield.CardsView)
                if (card is Card { IsPresentOnBattlefield: true } candidate && after?.Unavailable.Contains(card) != true
                    && LiveDefinition.Matches(group.Filter, scope, candidate))
                    count++;
        return count == 0 ? ManaCost.Zero : ManaCost.OfType(type, count);
    }

    private static Quantity.GreatestManaValueOf? GreatestControlledCommanderValue(QuantityDef amount) =>
        amount is QuantityDef.InView { Expression: Quantity.GreatestManaValueOf
            { Selector: ZoneSelector { Zone: ZoneType.Battlefield, Filter: var filter } zone } greatest }
        && filter is (ObjectFilter.And(ObjectFilter.IsCommander, ObjectFilter.ControlledByYou)
            or ObjectFilter.And(ObjectFilter.ControlledByYou, ObjectFilter.IsCommander))
        && zone == Selector.Permanents(filter) ? greatest : null;

    internal static Quantity.GreatestPowerOf? GreatestEntrantPower(QuantityDef amount) => amount is QuantityDef.InView
    {
        Expression: Quantity.GreatestPowerOf
        {
            Selector: ZoneSelector { Filter: ObjectFilter.And(_, ObjectFilter.EnteredThisTurn) } zone, Toughness: false,
        } power,
    } && zone == Selector.Permanents(zone.Filter) ? power : null;

    internal static Func<T> FixedChoice<T>(Func<T> choice) =>
        new ManaRead<T>(ManaReadFrom.FixedChoice, _ => choice()).Live;
}

/// <summary>CR 605.3b, 608.2h. One selected color, with its amount read from the
/// activating player's battlefield after the activation's costs are paid.</summary>
internal abstract record PostCostManaRead(Permanent Source, ObjectFilter Filter)
{
    internal bool HasFixedInputs => Filter.CanProjectMana && ManaRead.InputsOf(Filter) == PaymentReadInputs.None;
    internal abstract CharacteristicSet Characteristics { get; }
    protected abstract ManaCost PreviewFallback { get; }

    internal ManaCost Live(Player controller) => Read(controller, null)!;
    internal ManaCost? In(ManaPaymentState after) => Read(after.Payer, after);
    internal ManaCost Preview(Player controller) => Source.IsPresentOnBattlefield
        ? In(ManaPaymentState.Start(controller).WithTap(Source)) ?? PreviewFallback
        : PreviewFallback;

    protected abstract ManaCost? Read(Player controller, ManaPaymentState? after);
}

internal sealed record PostCostManaOutput(Permanent Source, ObjectFilter First, ManaCost Base, ManaCost Instead,
    ObjectFilter? Second = null)
    : PostCostManaRead(Source, Second is null ? First : First | Second)
{
    internal bool ChecksMinimumCreaturePower => Second is null && First is ObjectFilter.And(
        ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.PowerCompared { AtLeast: true });
    internal bool ChecksLandTypes => ManaRead.ReadsOnlyLandTypes(Filter);
    internal bool InsteadIncludesBase => Instead.White >= Base.White && Instead.Blue >= Base.Blue
        && Instead.Black >= Base.Black && Instead.Red >= Base.Red && Instead.Green >= Base.Green
        && Instead.Colorless >= Base.Colorless && Instead.PlainGeneric >= Base.PlainGeneric && Instead.Snow >= Base.Snow;
    internal override CharacteristicSet Characteristics => Filter.Reads | CharacteristicSet.Controller;

    // The printed base lets the player name the output when the preview cannot settle the amount.
    protected override ManaCost PreviewFallback => Base;
    protected override ManaCost? Read(Player controller, ManaPaymentState? after) =>
        (Second is { } second
            ? ManaRead.ReadBothControlled(Source, First, second, controller, after, ManaRead.Through(Filter.Reads), !ChecksLandTypes)
            : ManaRead.ReadControlledPermanents(Source, First, controller, ManaRead.Through(Filter.Reads), !ChecksLandTypes,
                after, beforeActivation: false)) switch
        {
            true => Instead,
            false => Base,
            null => null,
        };
}

internal readonly record struct CountedTapAmount(Func<Player, ManaCost>? Fixed,
    Quantity? Greatest, ManaColor Type, Func<ManaCost>? Preview = null);

/// <summary>CR 202.3, 605.3b, 608.2h, 903.3. Read the current mana value of each
/// selected commander permanent. Its designation survives a copy or face-down effect.</summary>
internal sealed record GreatestManaValueTapOutput(Permanent Source, Quantity.GreatestManaValueOf Amount, ManaColor Type)
    : PostCostManaRead(Source, ((ZoneSelector)Amount.Selector).Filter)
{
    internal override CharacteristicSet Characteristics => Amount.Reads;
    protected override ManaCost PreviewFallback => ManaCost.Zero;

    /// <summary>Whether paying a cost could raise the maximum: only the end of a control, copy or type effect
    /// can, on a commander that is on the battlefield now.</summary>
    internal bool CanRise => Source.Controller is { Game: { } game } payer && ManaPaymentState.HasTypeEffects(payer)
        && game.Players.Any(player => player.Zones.Battlefield.CardsView.Any(game.Commanders.IsCommander));

    internal ManaCost? AmountIfUnchanged(Player controller, IReadOnlySet<ICard> departures)
    {
        var amount = LiveMaximum(controller);
        return departures.Count == 0 || amount == LiveMaximum(controller, departures) ? Of(amount) : null;
    }

    /// <summary>Whether no commander on the battlefield, whoever controls it, is greater than the ones counted now.</summary>
    internal bool CountsTheGreatestCommander(Player controller) =>
        LiveMaximum(controller) >= LiveDefinition.GreatestManaValue((ZoneSelector)Selector.Permanents(new ObjectFilter.IsCommander()),
            new LiveScope(Source, controller, Source.ActiveEffects), null);

    private int LiveMaximum(Player controller, IReadOnlySet<ICard>? unavailable = null) =>
        LiveDefinition.GreatestManaValue((ZoneSelector)Amount.Selector,
            new LiveScope(Source, controller, Source.ActiveEffects), unavailable);

    protected override ManaCost? Read(Player controller, ManaPaymentState? after)
    {
        if (after?.CharacteristicView(Sublayer.Control, needsBoardFacts: false) is not { } projected)
            return Of(LiveMaximum(controller, after?.Unavailable));

        var view = projected.View;
        var scope = new EffectScope(view, Source.Ref, controller.Ref);
        foreach (var index in view.Board.IndexesIn(ZoneType.Battlefield))
        {
            var matches = projected.Matches(Filter, scope, index);
            // The projection leaves out an effect it can't follow. The live board still answers while the payment
            // has not changed what that effect gives.
            if (matches is null || matches == true && !projected.IsKnown(index, CharacteristicSet.ManaCost))
                return after.KeepsLiveCharacteristics(Source, Characteristics)
                    ? Of(LiveMaximum(controller, after.Unavailable)) : null;
        }
        return Of(Amount.Evaluate(scope, Source.Ref));
    }

    private ManaCost Of(int count) => count == 0 ? ManaCost.Zero : ManaCost.OfType(Type, count);
}
