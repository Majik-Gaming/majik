using Majik.Core.Abilities;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>What a frame shows, in one of three ways (#6085, PR B). Nothing is shown by default: <see cref="Of"/> with no part
/// throws, so a case cannot pass by saying nothing.</summary>
internal sealed class Shown<T>
{
    private readonly string? _nothing;
    private readonly string? _noCardYet;

    private Shown(IReadOnlyList<T> parts, string? nothing, string? noCardYet) =>
        (Parts, _nothing, _noCardYet) = (parts, nothing, noCardYet);

    /// <summary>What is shown, in the order it appears.</summary>
    internal IReadOnlyList<T> Parts { get; }

    /// <summary>No definition card of the pool has this frame, so nothing is said yet. A sweep that meets one fails.</summary>
    internal bool IsNoGeneratedCardYet => _noCardYet is not null;

    internal string? Reason => _nothing ?? _noCardYet;

    /// <summary>These parts are shown.</summary>
    internal static Shown<T> Of(params T[] parts) =>
        parts.Length == 0
            ? throw new ArgumentException("Of() shows nothing: say Nothing(why) if the frame adds none, or NoGeneratedCardYet(why).")
            : new Shown<T>(parts, null, null);

    /// <summary>The frame adds none (an as-enters choice is one replacement and no ability).</summary>
    internal static Shown<T> Nothing(string why) =>
        string.IsNullOrWhiteSpace(why) ? throw new ArgumentException("Say why the frame adds none.", nameof(why)) : new Shown<T>([], why, null);

    /// <summary>No generated card has this frame yet.</summary>
    internal static Shown<T> NoGeneratedCardYet(string why) =>
        string.IsNullOrWhiteSpace(why) ? throw new ArgumentException("Say why no card has it.", nameof(why)) : new Shown<T>([], null, why);
}

/// <summary>An ability of a built card: its exact runtime type and one value read from it, such as the definition it carries, a
/// keyword's name or the mana it makes. Without a value (<see cref="Of{TAbility}()"/>) the type alone is what the frame makes.</summary>
internal sealed class BuiltAbility
{
    private readonly Func<IAbility, object?> _read;
    private readonly object? _value;

    private BuiltAbility(Type type, Func<IAbility, object?> read, object? value) => (Type, _read, _value) = (type, read, value);

    internal Type Type { get; }

    internal static BuiltAbility Of<TAbility>(Func<TAbility, object?> read, object? value) where TAbility : class, IAbility =>
        new(typeof(TAbility), ability => read((TAbility)ability), value);

    internal static BuiltAbility Of<TAbility>() where TAbility : class, IAbility => new(typeof(TAbility), _ => null, null);

    internal bool Matches(IAbility built) => built.GetType() == Type && FrameExpectations.Same(_read(built), _value);

    internal string Describe() => _value is null ? Type.Name : $"{Type.Name}({FrameExpectations.Show(_value)})";

    internal static string Describe(IAbility built, IEnumerable<BuiltAbility> like) =>
        like.FirstOrDefault(part => part.Type == built.GetType()) is { } part && part._value is not null
            ? $"{built.GetType().Name}({FrameExpectations.Show(part._read(built))})" : built.GetType().Name;
}

/// <summary>A reading of a copy: a named function of the copy and the face that was copied. A value is read from what the copy
/// has (CR 707.2), never from what its frames say it should have.</summary>
internal sealed class CopyReading(
    string name, Func<Majik.Core.Cards.Permanent, Majik.Core.Definitions.FaceDef, IEnumerable<object?>> read,
    Func<Majik.Core.Definitions.FaceDef, IEnumerable<object?>>? alsoOnTheCopy = null, bool eachOnce = false)
{
    internal string Name { get; } = name;

    internal IEnumerable<object?> Read(Majik.Core.Cards.Permanent copy, Majik.Core.Definitions.FaceDef face) => read(copy, face);

    /// <summary>What the rules put on the copy beside the frames of this reading (CR 305.6: the mana abilities of the basic land types).</summary>
    internal IEnumerable<object?> AlsoOnTheCopy(Majik.Core.Definitions.FaceDef face) => alsoOnTheCopy?.Invoke(face) ?? [];

    /// <summary>The copy has the value once however many frames say it (a keyword is had, not counted).</summary>
    internal bool EachOnce { get; } = eachOnce;
}

/// <summary>What a frame shows on a copy: the values one <see cref="CopyReading"/> must read from it.</summary>
internal sealed class CopySighting(CopyReading where, params object?[] values)
{
    internal CopyReading Where { get; } = where;

    internal IReadOnlyList<object?> Values { get; } = values;
}
