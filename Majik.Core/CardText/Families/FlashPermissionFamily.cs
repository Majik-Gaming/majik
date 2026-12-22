using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>"You may cast [spells] as though they had flash.": the complete battlefield ability permitting the current
/// controller to cast those spells at instant timing (CR 117.1a, 702.8a). The parameters are the printed words before the
/// last "spells": "sorcery", "Dragon", "green creature", "Aura and Equipment", or two such phrases, "sorcery
/// spells and Dragon". Card types, subtypes and colours are read; a limit on when, how often or from where is not, and
/// neither is a bare colour.</summary>
public sealed class FlashPermissionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "flash-permission";

    // The name the done record of the first card proved with this family was written under.
    private const string FormerName = "green-creature-flash-permission";

    public const string TypePartition = "type";
    public const string SubtypePartition = "subtype";
    public const string CombinedPartition = "combined";
    public const string EitherPartition = "either";

    private const string Start = "You may cast ";
    private const string End = " spells as though they had flash.";
    private const string Joined = " spells and ";

    public FlashPermissionFamily()
        : base(FamilyName, [FamilyName, FormerName], ["CR 109.5", "CR 117.1a", "CR 601.3", "CR 609.4", "CR 611.3a", "CR 702.8a"]) =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348802659",
            Form = ProofForm.Scenarios,
            Partitions = [TypePartition, SubtypePartition, CombinedPartition, EitherPartition],
            Exclusions =
            [
                new(Scenario.LastKnownInformation, "CR 611.3a, 702.8a: only a current battlefield ability permits the cast."),
                new(Scenario.Replacement, "CR 601.3, 609.4, 614.1: the permission changes legal timing and produces no event."),
            ],
        };

    protected override bool ReadsInsetFaces => true;

    /// <summary>The partition of a reading: what its filter reads from the spell.</summary>
    public static string PartitionOf(LineReading reading) => FilterOf(reading.Parameters) switch
    {
        CostSpellFilter.Type => TypePartition,
        CostSpellFilter.Subtype => SubtypePartition,
        CostSpellFilter.Both => CombinedPartition,
        CostSpellFilter.Either => EitherPartition,
        _ => throw new NotSupportedException($"{FamilyName} does not read {reading.Parameters}."),
    };

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text)
    {
        if (line.Face is not null || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")
            || !text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith(End, StringComparison.Ordinal)
            || text.Length <= Start.Length + End.Length) return null;
        var words = text[Start.Length..^End.Length];
        return FilterOf(words) is null ? null : new(Name, words);
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && FilterOf(reading.Parameters) is not null
            ? Start + reading.Parameters + End : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null } && FilterOf(reading.Parameters) is { } filter
            ? Seq.Of<AbilityDef>(new StaticFlashPermissionDef(filter)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not StaticFlashPermissionDef { Spells: var filter }) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        return SpellCostReductionFamily.SourceOf(filter, namespaces) is { } written
            ? AbilitySourceCall.Needing($"WithAbility(new StaticFlashPermissionDef({written}))", [.. namespaces])
            : null;
    }

    /// <summary>The filter the words name, or null when they are not exactly words this family reads.</summary>
    private static CostSpellFilter? FilterOf(string words)
    {
        if (words.Split(Joined) is [var left, var right])
            return Phrase(left) is { } first && first is not CostSpellFilter.Either
                && Phrase(right) is { } second && second is not CostSpellFilter.Either
                ? new CostSpellFilter.Either(first, second, UsesAnd: true) : null;
        // A bare colour ("colorless spells") has no card to prove it with; a colour in a pair or before a type is read.
        return Phrase(words) is { } filter && filter is not CostSpellFilter.Color ? filter : null;
    }

    // One spelling for one filter: the words a reading cites are the ones the filter prints.
    private static CostSpellFilter? Phrase(string words) =>
        CostModifierFamily.ReadFilterWords(words, eachSpell: false) is { } filter && Reads(filter)
        && CostModifierFamily.Print(filter) == words ? filter : null;

    // "noncreature", "legendary" and a power bound are other permissions, with no proof here.
    private static bool Reads(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Type or CostSpellFilter.Subtype or CostSpellFilter.Color => true,
        CostSpellFilter.Both { Left: CostSpellFilter.Color, Right: CostSpellFilter.Type } => true,
        CostSpellFilter.Either either => Reads(either.Left) && Reads(either.Right),
        _ => false,
    };
}
