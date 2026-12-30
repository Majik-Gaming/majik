namespace Majik.Core.Definitions;

/// <summary>"With mana value N or less" / "or greater" / "mana value N" (CR 202.3), N a printed number, the announced X
/// (CR 107.3) or a number counted from the source. It is held beside a group's filter and not in it: a filter is constant data
/// and holds no X.</summary>
/// <param name="Value">The bound, evaluated once as the instruction is followed (CR 608.2h).</param>
/// <param name="AtLeast">True for "or greater".</param>
public sealed record ManaValueBound(QuantityDef Value, bool AtLeast) : IDefinitionData
{
    /// <summary>True for "mana value N" and "equal to N": neither less nor greater. <see cref="AtLeast"/> is false then.</summary>
    public bool Exactly { get; init; }

    /// <summary>Whether <paramref name="manaValue"/> meets the bound when its number is <paramref name="value"/>.</summary>
    internal bool Admits(int manaValue, int value) =>
        Exactly ? manaValue == value : AtLeast ? manaValue >= value : manaValue <= value;

    /// <summary>The number where no instruction is resolving: the printed one, or what <paramref name="source"/> holds now of the
    /// counter it names. Null for a number not known then (an X not yet announced).</summary>
    internal int? Known(Cards.Permanent? source) =>
        Value.Printed ?? (Value is QuantityDef.SourceCounters counted && source is not null
            ? source.Counters.Count(counted.Counter) : null);

    /// <summary>The number of a spell or ability on the stack: the printed one, the announced <paramref name="x"/>, or the counters
    /// <paramref name="source"/> had as the object <paramref name="named"/> (CR 608.2h).</summary>
    internal int? KnownOnTheStack(Cards.Permanent? source, Cards.ObjectRef? named, int? x) => Value switch
    {
        QuantityDef.X => x,
        QuantityDef.SourceCounters counted when source is not null =>
            Cards.ObjectViews.Of(source, named).Status.Counters.Count(counted.Counter),
        _ => Value.Printed,
    };

    /// <summary>The bound as C#, for a generated definition; null when its number has no spelling there.</summary>
    internal string? SourceIn(CardText.DefinitionSourceWriter writer) =>
        Value.SourceIn(writer) is { } value
            ? $"new ManaValueBound({value}, AtLeast: {(AtLeast ? "true" : "false")})" + (Exactly ? " { Exactly = true }" : "")
            : null;
}
