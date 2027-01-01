using System.Collections.Immutable;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 707.9 — the "…, except …" of a copy effect as definition data: what it changes in the values it copies, which are
/// copiable in turn (CR 707.9b). Used by every copy a definition makes. Never empty: an effect with no exception holds null.
/// </summary>
/// <param name="Name">The name the copy has.</param>
/// <param name="PowerToughness">"It's N/N" (CR 707.9d: the copied characteristic-defining ability goes).</param>
/// <param name="AddTypes">Card types added to the copied ones.</param>
/// <param name="AddSubtypes">Subtypes added to the copied ones.</param>
/// <param name="AddSupertypes">Supertypes added, after any removal (CR 205.4).</param>
/// <param name="RemoveSupertypes">Supertypes not copied.</param>
/// <param name="AddKeywords">Keywords added, by printed name (CR 707.9a).</param>
/// <param name="SetTypes">Card types that replace the copied type line (CR 205.1a).</param>
/// <param name="AddAbilities">Independent printed abilities added in order (CR 707.9a).</param>
/// <param name="SetColors">The named colors, empty for colorless, or absent to copy the colors.</param>
/// <param name="KeepAbility">The resolving host keeps the specific ability that makes the copy (CR 707.9a).</param>
/// <param name="CountedSize">The count that defines both power and toughness (CR 604.3, 707.9a).</param>
internal sealed record CopyExceptionsDef(
    string? Name = null,
    (int Power, int Toughness)? PowerToughness = null,
    Seq<CardType> AddTypes = default,
    Seq<CardSubtype> AddSubtypes = default,
    Seq<CardSupertype> AddSupertypes = default,
    Seq<CardSupertype> RemoveSupertypes = default,
    Seq<string> AddKeywords = default,
    Quantity? CountedSize = null,
    Seq<FrameDef> AddAbilities = default,
    Seq<CardType> SetTypes = default,
    Seq<ManaColor>? SetColors = null,
    bool KeepAbility = false) : IDefinitionData
{
    public string? Name { get; } = Name is null || !string.IsNullOrWhiteSpace(Name)
        ? Name : throw new ArgumentException("A copy's name is not blank.", nameof(Name));

    public (int Power, int Toughness)? PowerToughness { get; } = PowerToughness;

    public Quantity? CountedSize { get; } = CountedSize is not null && PowerToughness is not null
        ? throw new ArgumentException("A copy exception sets either a fixed or a counted size.", nameof(CountedSize))
        : CountedSize;

    public Seq<CardType> AddTypes { get; } = AddTypes;

    public Seq<CardSubtype> AddSubtypes { get; } = AddSubtypes;

    public Seq<CardSupertype> AddSupertypes { get; } = AddSupertypes;

    public Seq<CardSupertype> RemoveSupertypes { get; } = RemoveSupertypes;

    public Seq<ManaColor>? SetColors { get; } = SetColors is { } colors
        && colors.Any(color => color is not (ManaColor.White or ManaColor.Blue or ManaColor.Black or ManaColor.Red or ManaColor.Green))
        ? throw new ArgumentException("A set color is one of the five colors. An empty set is colorless.", nameof(SetColors))
        : SetColors;

    public Seq<FrameDef> AddAbilities { get; } = AddAbilities.All(frame => frame.CanCopyAsException)
        ? AddAbilities : throw new ArgumentException("Copy exceptions require independent abilities.", nameof(AddAbilities));

    public Seq<string> AddKeywords { get; } = Check(AddKeywords,
        Name is not null || PowerToughness is not null || CountedSize is not null || AddTypes.Count > 0 || AddSubtypes.Count > 0
        || AddSupertypes.Count > 0 || RemoveSupertypes.Count > 0 || AddKeywords.Count > 0 || AddAbilities.Count > 0
        || SetTypes.Count > 0 || SetColors is not null || KeepAbility);

    private static Seq<string> Check(Seq<string> keywords, bool changesAnything)
    {
        if (!changesAnything) throw new ArgumentException("A copy exception changes something; absence is null.");
        if (keywords.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("An added keyword has a name.", nameof(keywords));
        return keywords;
    }

    /// <summary>The runtime form. An absent kind stays null there, so it costs nothing.</summary>
    /// <exception cref="NotSupportedException">The host doesn't supply the ability the copy keeps.</exception>
    internal CopyExceptions ToExceptions() => KeepAbility
        ? throw new NotSupportedException("Only the effect that makes the copy can supply the ability it keeps (CR 707.9a).")
        : new(
        Name: Name,
        PowerToughness: PowerToughness,
        AddTypes: Array(AddTypes),
        AddSubtypes: Array(AddSubtypes),
        RemoveSupertypes: Array(RemoveSupertypes),
        AddKeywords: Array(AddKeywords),
        Colors: SetColors is { } colors ? [.. colors] : null,
        AddSupertypes: Array(AddSupertypes))
    {
        CountedSize = CountedSize,
        AddAbilities = AddAbilities,
        SetTypeLine = SetTypes.Count == 0 ? null : new(SetTypes.ToImmutableHashSet(),
            Enum.GetValues<CardSubtype>().Where(subtype => SubtypeClasses.PermanentType(subtype) is { } type
                && SetTypes.Contains(type) && !AddSubtypes.Any(added => SubtypeClasses.PermanentType(added) == type))
                .ToImmutableHashSet()),
    };

    private static T[]? Array<T>(Seq<T> items) => items.Count == 0 ? null : [.. items];

    /// <summary>The C# that makes this record, in a generated definition.</summary>
    internal string SourceIn(DefinitionSourceWriter writer)
    {
        var parts = new List<string>();
        if (Name is not null) parts.Add($"Name: {writer.Self(Name)}");
        if (PowerToughness is var (power, toughness))
            parts.Add($"PowerToughness: ({DefinitionLiterals.Number(power)}, {DefinitionLiterals.Number(toughness)})");
        if (CountedSize is { } count)
        {
            var source = QuantitySource.Write(count, writer)
                ?? throw new InvalidOperationException("The copy exception's count has no definition source.");
            writer.Namespaces.Add("Majik.Core.Layers");
            parts.Add($"CountedSize: {source}");
        }
        Add(nameof(SetTypes), SetTypes, static type => $"CardType.{type}");
        Add(nameof(AddTypes), AddTypes, static type => $"CardType.{type}");
        Add(nameof(AddSubtypes), AddSubtypes, static type => $"CardSubtype.{type}");
        Add(nameof(AddSupertypes), AddSupertypes, static type => $"CardSupertype.{type}");
        Add(nameof(RemoveSupertypes), RemoveSupertypes, static type => $"CardSupertype.{type}");
        Add(nameof(AddKeywords), AddKeywords, DefinitionLiterals.Literal);
        if (SetColors is { } colors)
            parts.Add(writer.Using("Majik.Core.ValueObjects", colors.Count == 0
                ? "SetColors: default(Seq<ManaColor>)"
                : $"SetColors: Seq.Of({string.Join(", ", colors.Select(color => $"ManaColor.{color}"))})"));
        if (KeepAbility) parts.Add("KeepAbility: true");
        if (AddAbilities.Count > 0)
            parts.Add($"AddAbilities: Seq.Of<FrameDef>({string.Join(", ", AddAbilities.Select(ability =>
                QuotedAbility.SourceOfCopy(ability, writer) ?? throw new InvalidOperationException("Copy ability has no definition source.")))})");
        if (SetTypes.Count + AddTypes.Count + AddSubtypes.Count + AddSupertypes.Count + RemoveSupertypes.Count > 0)
            writer.Namespaces.Add("Majik.Core.Cards.Types");
        return writer.Using("Majik.Core.Definitions", $"new CopyExceptionsDef({string.Join(", ", parts)})");

        void Add<T>(string name, Seq<T> items, Func<T, string> spell)
        {
            if (items.Count > 0) parts.Add($"{name}: Seq.Of({string.Join(", ", items.Select(spell))})");
        }
    }
}
