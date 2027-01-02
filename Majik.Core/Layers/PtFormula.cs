using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Layers;

/// <summary>
/// Layer 7 (CR 613.4) — a power and a toughness, each a <see cref="Quantity"/>
/// read from the view under construction; null leaves that one alone ("its base
/// toughness becomes 1"). Layer 7a and 7b set to the values, 7c adds them.
/// </summary>
public sealed record PtFormula(Quantity? Power, Quantity? Toughness)
{
    /// <summary>The numbers <paramref name="power"/>/<paramref name="toughness"/>.</summary>
    public static PtFormula Of(int power, int toughness) => new(Quantity.Of(power), Quantity.Of(toughness));

    /// <summary>"Power and toughness are each equal to …".</summary>
    public static PtFormula Each(Quantity value) => new(value, value);

    /// <summary>What the two quantities read from the rows of the view.</summary>
    internal CharacteristicSet Reads =>
        (Power?.Reads ?? CharacteristicSet.None) | (Toughness?.Reads ?? CharacteristicSet.None);

    internal ObjectCharacteristics Set(ObjectCharacteristics row, in PartContext context)
    {
        var (power, toughness) = Evaluate(context);
        return row with { Power = power ?? row.Power, Toughness = toughness ?? row.Toughness };
    }

    internal ObjectCharacteristics Add(ObjectCharacteristics row, in PartContext context)
    {
        var (power, toughness) = Evaluate(context);
        return row with
        {
            Power = power is { } p ? (row.Power ?? 0) + p : row.Power,
            Toughness = toughness is { } t ? (row.Toughness ?? 0) + t : row.Toughness,
        };
    }

    private (int? Power, int? Toughness) Evaluate(in PartContext context)
    {
        int? power = Known(Power, context) ? Power!.Evaluate(context.Scope, context.Affected.Ref) : null;
        return (power, Power == Toughness ? power
            : Known(Toughness, context) ? Toughness!.Evaluate(context.Scope, context.Affected.Ref) : null);
    }

    private static bool Known(Quantity? value, in PartContext context) =>
        value is not null && (!context.Scope.View.Board.IsManaProjection || value.CanProjectMana(context.Scope.View.Board));
}

/// <summary>
/// A number read from the view under construction: a small expression tree
/// ("the number of card types among cards in all graveyards", "your life
/// total").
/// </summary>
public abstract record Quantity
{
    private protected Quantity() { }

    /// <param name="scope">The view, the effect's source and "you".</param>
    /// <param name="affected">The object the value is for.</param>
    public abstract int Evaluate(EffectScope scope, ObjectRef affected);

    /// <summary>The characteristics the value reads from the rows of the view: with every one
    /// of them the same on every row, the value is the same. An effect of the same sublayer
    /// that changes none of them cannot change it (CR 613.8a).</summary>
    internal abstract CharacteristicSet Reads { get; }

    internal virtual bool CanProjectMana(BoardState board) => true;

    /// <summary>The number, for a quantity that is one.</summary>
    internal virtual int? Fixed => null;

    /// <summary>Whether the printed words take away: a negative number, or "-1/-1 for each".</summary>
    internal bool CanBeNegative => this is Negated or Product { Times: < 0 } || Fixed < 0;

    /// <summary>The number of <paramref name="kind"/> counters on the source ("for each charge counter on it").</summary>
    public static Quantity CountersOnSource(CounterType kind) => new SourceCounterCount(kind);

    /// <summary>The value of the last band the number of <paramref name="kind"/> counters on the
    /// source is in (a leveler's printed power or toughness, CR 711.2); 0 outside every band.</summary>
    public static Quantity ByCountersOnSource(CounterType kind, IEnumerable<(int Min, int Max, int Value)> bands) =>
        new BandedByCounters(kind, bands.ToImmutableArray());

    public static implicit operator Quantity(int value) => Of(value);

    public static Quantity Of(int value) => new Constant(value);

    /// <summary>The number of objects <paramref name="selector"/> picks out.</summary>
    public static Quantity Count(Selector selector) => new CountOf(RequireViewSelector(selector));

    internal static Quantity CountInEachGraveyard(Selector selector) =>
        new CountOf(RequireViewSelector(selector)) { EachGraveyard = true };

    /// <summary>The greatest power of a creature the selector picks (CR 107.1b, 107.2, 208.3).</summary>
    public static Quantity GreatestPower(Selector selector) => new GreatestPowerOf(RequireViewSelector(selector));

    /// <summary>The highest effective toughness in a group of creatures, or zero for an empty group.</summary>
    public static Quantity GreatestToughness(Selector selector) => new GreatestPowerOf(RequireViewSelector(selector)) { Toughness = true };

    /// <summary>The greatest mana value among the objects the selector picks (CR 202.3, 107.2).</summary>
    public static Quantity GreatestManaValue(Selector selector) => new GreatestManaValueOf(RequireViewSelector(selector));

    /// <summary>The combined mana values of the selected objects (CR 202.3).</summary>
    public static Quantity TotalManaValue(Selector selector) => new TotalManaValueOf(RequireViewSelector(selector));

    /// <summary>The number of colors represented in the selected permanents (CR 105.2).</summary>
    public static Quantity ColorsAmong(Selector selector) => new DistinctOf(RequireViewSelector(selector), DistinctMeasure.Color);

    /// <summary>A calculated modifier amount uses zero when it would be negative (CR 107.1b).</summary>
    public static Quantity Nonnegative(Quantity quantity) => new AtLeastZero(quantity);

    /// <summary>The number of card types among the objects <paramref name="selector"/> picks out (Tarmogoyf).</summary>
    public static Quantity CardTypesAmong(Selector selector) => new CardTypesOf(RequireViewSelector(selector));

    /// <summary>The number of different mana values among the selected cards (CR 202.3).</summary>
    public static Quantity ManaValuesAmong(Selector selector) =>
        selector is ZoneSelector { Zone: Zones.ZoneType.Graveyard }
            ? new ManaValuesOf(selector)
            : throw new ArgumentException("This measure counts mana values among graveyard cards.", nameof(selector));

    /// <summary>How many of the selected permanents have different current names (CR 201.2a, 201.2b): "differently named".</summary>
    public static Quantity DistinctNamesAmong(Selector selector) =>
        selector is ZoneSelector { Zone: Zones.ZoneType.Battlefield }
            ? new DistinctOf(selector, DistinctMeasure.Name)
            : throw new ArgumentException("This measure counts names among battlefield permanents.", nameof(selector));

    /// <summary>The number of different basic land types among the objects <paramref name="selector"/> picks out (domain).</summary>
    public static Quantity BasicLandTypesAmong(Selector selector) => new BasicLandTypesOf(RequireViewSelector(selector));

    /// <summary>The number of creatures in your party (CR 700.8).</summary>
    public static Quantity YourParty { get; } = new PartyOfYou();

    /// <summary>"Your life total".</summary>
    public static Quantity YourLife { get; } = new LifeOfYou();

    /// <summary>The greatest current mana value of the commanders you began the game with (CR 903.3e).</summary>
    public static Quantity YourGreatestCommanderManaValue { get; } = new GreatestCommanderManaValueOfYou();

    public static Quantity operator +(Quantity a, Quantity b) => new Sum(a, b);

    public static Quantity operator -(Quantity a) => new Negated(a);

    /// <summary>"+2/+2 for each": <paramref name="a"/>, <paramref name="times"/> times over.</summary>
    public static Quantity operator *(Quantity a, int times) => new Product(a, times);

    public static Quantity operator -(Quantity a, Quantity b) => new Sum(a, new Negated(b));

    /// <summary>The escape hatch: a static function of the view, the scope's
    /// source and the affected object. Counted; it only falls.</summary>
    public static Quantity Custom(Func<EffectScope, ObjectRef, int> value) =>
        new CustomQuantity(StaticFunction.Require(value, nameof(value)));

    private static CharacteristicSet ReadsOf(Selector selector) =>
        selector is ViewSelector inView ? inView.Reads : CharacteristicSet.All;

    private static bool CanProject(Selector selector, BoardState board) =>
        selector.CanProjectMana && (!board.HasUnprojectedManaMoves || selector is not ZoneSelector { Zone: not Zones.ZoneType.Battlefield });

    private static Selector RequireViewSelector(Selector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (!selector.ReadsCharacteristicsView)
            throw new ArgumentException(
                "A quantity of a layer part counts in the view under construction (CR 613.6): use a selector that reads it.",
                nameof(selector));
        return selector;
    }

    [Definitions.Metadata.DefinitionScalar]
    internal sealed record Constant(int Value) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) => Value;
        internal override int? Fixed => Value;
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record CountOf(Selector Selector) : Quantity
    {
        // "Each graveyard" and "all graveyards" count the same objects (CR 608.2h).
        internal bool EachGraveyard { get; init; }

        internal ZoneSelector? PublicHiddenCount => Selector is ZoneSelector
        {
            Zone: Zones.ZoneType.Hand or Zones.ZoneType.Library,
            Filter: ObjectFilter.AnyObject or ObjectFilter.OwnedByTheController,
        } zone ? zone : null;

        public override int Evaluate(EffectScope scope, ObjectRef affected)
        {
            if (PublicHiddenCount is { } hidden
                && scope.View.Board.HiddenZoneCounts?.TryGetValue(hidden.Zone, out var counts) == true)
                return hidden.Filter is ObjectFilter.OwnedByTheController
                    ? counts.GetValueOrDefault(scope.You) : counts.Values.Sum();
            if (Selector is ZoneSelector { Zone: Zones.ZoneType.Graveyard } graveyard)
            {
                var count = 0;
                foreach (var index in scope.View.Board.IndexesIn(Zones.ZoneType.Graveyard))
                    if (graveyard.IncludesGraveyardCard(scope, index)) count++;
                return count;
            }
            if (Selector is ZoneSelector { Zone: Zones.ZoneType.Exile } exile)
            {
                var board = scope.View.Board;
                var count = 0;
                foreach (var index in board.IndexesIn(Zones.ZoneType.Exile))
                    if (SourceSelector.Admits(exile.Filter, scope, board.Objects[index])) count++;
                return count;
            }
            return Selector.Select(scope).Count;
        }

        internal override CharacteristicSet Reads => ReadsOf(Selector);
        internal override bool CanProjectMana(BoardState board) => CanProject(Selector, board);
    }

    internal sealed record GreatestPowerOf(Selector Selector) : Quantity
    {
        public bool Toughness { get; init; }

        public override int Evaluate(EffectScope scope, ObjectRef affected)
        {
            int? greatest = null;
            foreach (var obj in Selector.Select(scope))
            {
                var row = scope.View[obj];
                if (row.Types.Contains(CardType.Creature) && (Toughness ? row.Toughness : row.Power) is { } power)
                    greatest = greatest is { } previous ? Math.Max(previous, power) : power;
            }
            return greatest ?? 0;
        }

        internal override CharacteristicSet Reads => ReadsOf(Selector) | CharacteristicSet.Types
            | (Toughness ? CharacteristicSet.Toughness : CharacteristicSet.Power);
        internal override bool CanProjectMana(BoardState board) => CanProject(Selector, board);
    }

    internal sealed record GreatestManaValueOf(Selector Selector) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected)
        {
            var greatest = 0;
            if (Selector is ZoneSelector { Zone: Zones.ZoneType.Graveyard } graveyard)
            {
                foreach (var index in scope.View.Board.IndexesIn(Zones.ZoneType.Graveyard))
                    if (graveyard.IncludesGraveyardCard(scope, index))
                        greatest = Math.Max(greatest, scope.View.Row(index).ManaValue);
            }
            else
                foreach (var obj in Selector.Select(scope))
                    greatest = Math.Max(greatest, scope.View[obj].ManaValue);
            return greatest;
        }

        internal override CharacteristicSet Reads => ReadsOf(Selector) | CharacteristicSet.ManaCost;
        internal override bool CanProjectMana(BoardState board) => CanProject(Selector, board);
    }

    internal sealed record TotalManaValueOf(Selector Selector) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected)
        {
            var total = 0;
            foreach (var obj in Selector.Select(scope))
                total += scope.View[obj].ManaValue;
            return total;
        }

        internal override CharacteristicSet Reads => ReadsOf(Selector) | CharacteristicSet.ManaCost;
        internal override bool CanProjectMana(BoardState board) => CanProject(Selector, board);
    }

    internal sealed record AtLeastZero(Quantity A) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) => Math.Max(0, A.Evaluate(scope, affected));
        internal override CharacteristicSet Reads => A.Reads;
        internal override bool CanProjectMana(BoardState board) => A.CanProjectMana(board);
    }

    internal sealed record CardTypesOf(Selector Selector) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected)
        {
            var seen = 0;
            if (Selector is ZoneSelector { Zone: Zones.ZoneType.Graveyard } graveyard)
            {
                foreach (var index in scope.View.Board.IndexesIn(Zones.ZoneType.Graveyard))
                    if (graveyard.IncludesGraveyardCard(scope, index))
                        foreach (var type in scope.View.Row(index).Types) seen |= 1 << (int)type;
            }
            else
                foreach (var obj in Selector.Select(scope))
                    foreach (var type in scope.View[obj].Types) seen |= 1 << (int)type;
            return System.Numerics.BitOperations.PopCount((uint)seen);
        }

        internal override CharacteristicSet Reads => ReadsOf(Selector) | CharacteristicSet.Types;
        internal override bool CanProjectMana(BoardState board) => CanProject(Selector, board);
    }

    internal sealed record ManaValuesOf(Selector Selector) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected)
        {
            var seen = new ManaValueCount();
            var graveyard = (ZoneSelector)Selector;
            foreach (var index in scope.View.Board.IndexesIn(Zones.ZoneType.Graveyard))
                if (graveyard.IncludesGraveyardCard(scope, index))
                    seen.Include(scope.View.Row(index).ManaValue);
            return seen.Value;
        }

        internal override CharacteristicSet Reads => ReadsOf(Selector) | CharacteristicSet.ManaCost;
        internal override bool CanProjectMana(BoardState board) => CanProject(Selector, board);
    }

    // Printed costs fit in the bit set. A larger custom or combined value still counts once.
    internal struct ManaValueCount
    {
        private ulong _seen;
        private HashSet<int>? _large;

        internal readonly int Value => System.Numerics.BitOperations.PopCount(_seen) + (_large?.Count ?? 0);

        internal void Include(int value)
        {
            if ((uint)value < 64) _seen |= 1UL << value;
            else (_large ??= []).Add(value);
        }
    }

    internal enum DistinctMeasure { Name, Color }

    // CR 105.2: colorless is the absence of a color.
    internal static uint ColorBit(ManaColor color) => color is >= ManaColor.White and <= ManaColor.Green
        ? 1u << (int)color : 0;

    internal sealed record DistinctOf(Selector Selector, DistinctMeasure Measure) : Quantity
    {
        internal CharacteristicSet MeasuredCharacteristics => Measure switch
        {
            DistinctMeasure.Name => CharacteristicSet.Name,
            DistinctMeasure.Color => CharacteristicSet.Colors,
            _ => throw new ArgumentOutOfRangeException(nameof(Measure)),
        };

        public override int Evaluate(EffectScope scope, ObjectRef affected)
        {
            if (Measure == DistinctMeasure.Color)
            {
                uint colors = 0;
                foreach (var obj in Selector.Select(scope))
                    foreach (var color in scope.View[obj].Colors)
                        colors |= ColorBit(color);
                return System.Numerics.BitOperations.PopCount(colors);
            }
            var names = new ObjectNames.DistinctCount();
            foreach (var obj in Selector.Select(scope))
                names.Include(scope.View.NamesOf(obj));
            return names.Value;
        }

        internal override CharacteristicSet Reads => ReadsOf(Selector) | MeasuredCharacteristics;
        internal override bool CanProjectMana(BoardState board) => CanProject(Selector, board);
    }

    internal sealed record BasicLandTypesOf(Selector Selector) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected)
        {
            uint seen = 0;
            foreach (var obj in Selector.Select(scope))
                foreach (var subtype in scope.View[obj].Subtypes)
                    seen |= BasicLandManaColors.Bit(subtype);
            return System.Numerics.BitOperations.PopCount(seen);
        }

        internal override CharacteristicSet Reads => ReadsOf(Selector) | CharacteristicSet.Subtypes;
        internal override bool CanProjectMana(BoardState board) => CanProject(Selector, board);
    }

    internal sealed record Product(Quantity A, int Times) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) => A.Evaluate(scope, affected) * Times;
        internal override CharacteristicSet Reads => A.Reads;
        internal override bool CanProjectMana(BoardState board) => A.CanProjectMana(board);
    }

    /// <summary>The unspent mana of one type, or of all types.</summary>
    public static Quantity Unspent(ValueObjects.ManaColor? color = null) => new UnspentMana(color);

    internal sealed record UnspentMana(ValueObjects.ManaColor? Color) : Quantity
    {
        internal int Count(ValueObjects.ManaCounts pool) => Color is { } c ? pool[c] : pool.Total;
        public override int Evaluate(EffectScope scope, ObjectRef affected) =>
            Count(scope.View.Board.Find(scope.You)?.Unspent ?? default);
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record PartyOfYou : Quantity
    {
        internal override CharacteristicSet Reads => CharacteristicSet.Types | CharacteristicSet.Subtypes | CharacteristicSet.Controller;

        public override int Evaluate(EffectScope scope, ObjectRef affected)
        {
            var party = new PartyMembership();
            foreach (var index in scope.View.Board.IndexesIn(Zones.ZoneType.Battlefield))
            {
                var row = scope.View.Row(index);
                if (row.Controller != scope.You || !row.Types.Contains(CardType.Creature)) continue;
                if (party.Include(row.Subtypes.Contains(CardSubtype.Cleric), row.Subtypes.Contains(CardSubtype.Rogue),
                    row.Subtypes.Contains(CardSubtype.Warrior), row.Subtypes.Contains(CardSubtype.Wizard))) return 4;
            }
            return party.Size;
        }
    }

    internal sealed record LifeOfYou : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) =>
            scope.View.Board.Find(scope.You)?.Life ?? 0;

        /// <summary>A life total is the board's, which no layer changes.</summary>
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record GreatestCommanderManaValueOfYou : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected)
        {
            var greatest = scope.View.Board.OmittedCommanderManaValues?.GetValueOrDefault(scope.You) ?? 0;
            foreach (var commander in scope.View.Board.Objects)
                if (commander.Commander && commander.Owner == scope.You)
                    greatest = Math.Max(greatest, commander.CommanderManaValueOverride ?? scope.View[commander.Ref].ManaValue);
            return greatest;
        }

        internal override CharacteristicSet Reads => CharacteristicSet.ManaCost;
        internal override bool CanProjectMana(BoardState board) => !board.HasUnprojectedCommanderMoves;
    }

    internal sealed record Sum(Quantity A, Quantity B) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) =>
            A.Evaluate(scope, affected) + B.Evaluate(scope, affected);

        internal override CharacteristicSet Reads => A.Reads | B.Reads;
        internal override bool CanProjectMana(BoardState board) => A.CanProjectMana(board) && B.CanProjectMana(board);
    }

    internal sealed record Negated(Quantity A) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) => -A.Evaluate(scope, affected);
        internal override CharacteristicSet Reads => A.Reads;
        internal override bool CanProjectMana(BoardState board) => A.CanProjectMana(board);
    }

    /// <summary>The power, or the toughness, of the last <paramref name="Card"/> exiled with the source (CR 607.2a);
    /// 0 when none is.</summary>
    internal sealed record OfLastExiled(ObjectFilter Card, bool Toughness) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) =>
            scope.View.Board.Find(scope.Source) is { } source && LinkedExileRead.Last(scope, source, Card) is { } card
                ? (Toughness ? scope.View[card].Toughness : scope.View[card].Power) ?? 0 : 0;

        internal override CharacteristicSet Reads =>
            Card.Reads | (Toughness ? CharacteristicSet.Toughness : CharacteristicSet.Power);
    }

    internal sealed record SourceCounterCount(CounterType Kind) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) =>
            scope.View.Board.Find(scope.Source)?.CountOf(Kind) ?? 0;

        /// <summary>Counters are the board's, which no layer changes.</summary>
        internal override CharacteristicSet Reads => CharacteristicSet.None;
    }

    internal sealed record BandedByCounters(CounterType Kind, ImmutableArray<(int Min, int Max, int Value)> Bands) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) =>
            At(scope.View.Board.Find(scope.Source)?.CountOf(Kind) ?? 0);

        internal override CharacteristicSet Reads => CharacteristicSet.None;

        internal int At(int count)
        {
            var value = 0;
            foreach (var band in Bands)
                if (count >= band.Min && count <= band.Max) value = band.Value;
            return value;
        }

        public bool Equals(BandedByCounters? other) =>
            other is not null && Kind == other.Kind && Bands.SequenceEqual(other.Bands);

        public override int GetHashCode() => HashCode.Combine(Kind, Bands.Length);
    }

    [DefinitionRuntimeOnly("An executable quantity callback.")]
    internal sealed record CustomQuantity(Func<EffectScope, ObjectRef, int> Value) : Quantity
    {
        public override int Evaluate(EffectScope scope, ObjectRef affected) => Value(scope, affected);

        /// <summary>A function may read anything.</summary>
        internal override CharacteristicSet Reads => CharacteristicSet.All;
        internal override bool CanProjectMana(BoardState board) => false;
    }
}
