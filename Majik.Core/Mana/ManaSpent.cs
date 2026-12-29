using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.ValueObjects;

namespace Majik.Core.Mana;

/// <summary>
/// CR 601.2h — the mana spent to cast a spell: the units of mana the
/// payment spent, each with its type, source and snow and Treasure flags
/// (<see cref="SpentMana"/>). It is made once, from the payment's receipt, and
/// every question about "the mana spent to cast it" ("if {R}{R} was spent", "{N} or more mana was spent",
/// converge, adamant) is a read of it: a count kept beside it would be a second record.
/// <para>It is on the spell and on the permanent the spell becomes (CR 400.7d).
/// A spell that is cast without paying, and a copy of a spell (CR 707.10, not
/// cast), have <see cref="None"/>. Life paid for Phyrexian mana (CR 107.4f),
/// tapped creatures (convoke, CR 702.51) and exiled cards (delve, CR 702.66)
/// are no mana and are not in it.</para>
/// <para>Immutable, and made of values only (no restriction or rider, which
/// can close over objects of the game): every copy of a game shares it
/// (<see cref="Majik.Core.Simulation.SimRebinder"/>).</para>
/// </summary>
public sealed class ManaSpent : IEquatable<ManaSpent>
{
    /// <summary>No mana was spent.</summary>
    public static ManaSpent None { get; } = new([]);

    private readonly ImmutableArray<SpentMana> _units;

    private ManaSpent(ImmutableArray<SpentMana> units) => _units = units;

    /// <summary>The record of <paramref name="spent"/>, the units a payment
    /// spent; <see cref="None"/> when it spent none.</summary>
    public static ManaSpent Of(IReadOnlyList<ManaUnit> spent)
    {
        ArgumentNullException.ThrowIfNull(spent);
        if (spent.Count == 0) return None;
        var units = ImmutableArray.CreateBuilder<SpentMana>(spent.Count);
        for (var i = 0; i < spent.Count; i++)
            units.Add(new SpentMana(spent[i].Color, spent[i].Source, spent[i].Snow, spent[i].Treasure));
        return new ManaSpent(units.MoveToImmutable());
    }

    /// <summary>Each unit spent, in the order the payment spent them.</summary>
    public IReadOnlyList<SpentMana> Units => _units;

    /// <summary>How much mana was spent (CR 601.2h).</summary>
    public int Total => _units.Length;

    /// <summary>No mana was spent: the spell was cast for free, or paid with
    /// life or by other means alone.</summary>
    public bool IsEmpty => _units.IsEmpty;

    /// <summary>How many units of <paramref name="color"/> were spent
    /// (CR 702.44b); colourless mana is no colour's.</summary>
    public int OfColor(ManaColor color)
    {
        var count = 0;
        foreach (var unit in _units)
            if (unit.Color == color) count++;
        return count;
    }

    /// <summary>The largest amount of a single color actually spent (CR 106.1b, 601.2h).</summary>
    internal int MostOfAColor => Math.Max(Math.Max(OfColor(ManaColor.White), OfColor(ManaColor.Blue)),
        Math.Max(OfColor(ManaColor.Black), Math.Max(OfColor(ManaColor.Red), OfColor(ManaColor.Green))));

    /// <summary>The colours of the mana spent (CR 106.1b), each once, in the
    /// order they were first spent (converge, sunburst: CR 702.44a).</summary>
    public IReadOnlyList<ManaColor> DistinctColors
    {
        get
        {
            var colors = new List<ManaColor>(5);
            foreach (var unit in _units)
                if (unit.Color != ManaColor.Colorless && !colors.Contains(unit.Color)) colors.Add(unit.Color);
            return colors;
        }
    }

    /// <summary>How many units of snow mana were spent (CR 107.4h).</summary>
    public int Snow
    {
        get
        {
            var count = 0;
            foreach (var unit in _units)
                if (unit.Snow) count++;
            return count;
        }
    }

    /// <summary>How many units of mana a Treasure produced were spent
    /// (CR 601.2h; the source as it was when it made the mana).</summary>
    public int Treasure
    {
        get
        {
            var count = 0;
            foreach (var unit in _units)
                if (unit.Treasure) count++;
            return count;
        }
    }

    /// <summary>How many units the object <paramref name="source"/> produced (CR 106.3): "mana from this" of a
    /// source that is known. It does not say what that object was: a source may have changed since, and its last
    /// known information is not kept for a record. A card that asks for mana from a kind of source reads what was
    /// recorded on the mana as it was produced (<see cref="Treasure"/>, <see cref="Snow"/>).</summary>
    public int From(ObjectRef source)
    {
        var count = 0;
        foreach (var unit in _units)
            if (unit.Source == source) count++;
        return count;
    }

    public bool Equals(ManaSpent? other) =>
        other is not null && (ReferenceEquals(this, other) || _units.AsSpan().SequenceEqual(other._units.AsSpan()));

    public override bool Equals(object? obj) => Equals(obj as ManaSpent);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var unit in _units) hash.Add(unit);
        return hash.ToHashCode();
    }
}

/// <summary>One unit of mana that was spent (CR 106.1): its type, the object
/// that produced it (CR 106.3), whether it is snow mana (CR 107.4h) and whether a Treasure made it.</summary>
/// <param name="Color">The mana's type (CR 106.1b).</param>
/// <param name="Source">The object that produced it; <c>default</c> for mana
/// placed by a starting position.</param>
/// <param name="Snow">A snow source produced it.</param>
/// <param name="Treasure">The source was a Treasure when it produced it.</param>
public readonly record struct SpentMana(ManaColor Color, ObjectRef Source, bool Snow, bool Treasure = false);
