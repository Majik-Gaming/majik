using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A spell's own cost lowered by what is on the battlefield (CR 601.2f, 118.7): "Affinity for &lt;noun&gt;" (CR 702.41),
/// "Undaunted" (CR 702.125), "This spell costs {N} less to cast for each &lt;noun&gt; you control." (also "on the
/// battlefield", or "with power N or greater") and "This spell costs {X} less to cast, where X is the total power
/// (or mana value) of &lt;noun&gt; you control."
/// </summary>
/// <remarks>
/// The words are read and printed by <see cref="CostModifierFamily"/>, the one parser of these words, so the family adds the
/// claim, the citation and the generator form and not a second grammar. The frame is the <see cref="CostModifierDef"/> the
/// shared calculation (<c>CostReduction.GetEffectiveCost</c>) already runs for the spell it is printed on. A noun the filter
/// cannot hold, or a count of another thing (a graveyard, a party, attacking creatures), is not read.
/// <para>The parameters are <c>affinity;noun</c>, <c>undaunted</c>, <c>per-permanent;amount;noun;you|all[;power]</c> and
/// <c>total;power|mana value;noun</c>, with the noun in the singular.</para>
/// </remarks>
public sealed class SelfCostReductionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "self-cost-reduction";

    // What the count is taken of, and so what a mutation of a reading changes.
    public const string AffinityPartition = "affinity";
    public const string UndauntedPartition = "undaunted";
    public const string PerPermanentPartition = "per-permanent";
    public const string TotalPartition = "total";

    private const string You = "you";
    private const string All = "all";
    private const string Power = "power";
    private const string ManaValue = "mana value";

    public SelfCostReductionFamily() : base(FamilyName, "CR 601.2f", "CR 118.7", "CR 702.41", "CR 702.125") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984649",
        Form = ProofForm.Scenarios,
        Partitions = [AffinityPartition, UndauntedPartition, PerPermanentPartition, TotalPartition],
        Exclusions =
        [
            new ScenarioExclusion(Scenario.Replacement,
                "CR 118.7, 601.2f, 614.1: applying a cost reduction produces no event, so nothing replaces it"),
        ],
    };

    /// <summary>The partition of a reading: what the count is taken of.</summary>
    public static string PartitionOf(LineReading reading) => reading.Parameters.Split(';')[0];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && card.Faces.Count == 0 && LineText.HasOneFace(card) ? ReadLine(text, card) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (CostModifierFamily.ReadSpellReduction(text) is not { } frame || ParametersOfFrame(frame) is not { } parameters)
            return null;
        // The render is the independent check: a line the frame does not print back word for word is not this family's.
        return Print(frame) == text || text.StartsWith(Print(frame) + " (", StringComparison.Ordinal)
            ? new LineReading(Name, parameters) : null;
    }

    protected override string? PrintLine(LineReading reading) => FrameOf(reading.Parameters) is { } frame ? Print(frame) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null && FrameOf(reading.Parameters) is { } frame
            ? Seq.Of<AbilityDef>(frame)
            : null;

    private static string Print(CostModifierDef frame) =>
        CostModifierFamily.RenderSpellReduction(frame, (CostZoneAmount)frame.Amount!);

    /// <summary>The parameters of a frame this family writes, or null when the frame is not exactly one of the shapes the
    /// reader makes: a count or sum of the permanents of a filter the words hold, on the battlefield.</summary>
    private static string? ParametersOfFrame(CostModifierDef frame)
    {
        if (frame is not { Amount: CostZoneAmount { Zone: ZoneType.Battlefield, AtLeast: null } amount } || frame.Generic < 1
            || (amount.Filter is { } held && SpellCostReductionFamily.SourceOf(held, new HashSet<string>()) is null)
            || amount.Filter is CostSpellFilter.PermanentCard or CostSpellFilter.CreaturePower)
            return null;
        var noun = amount.Filter is { } filter ? CostModifierFamily.Print(filter) : null;
        var parameters = (frame.PrintedKeyword, noun) switch
        {
            (CostKeyword.Undaunted, null) => UndauntedPartition,
            (CostKeyword.Affinity, { } word) => $"{AffinityPartition};{word}",
            (CostKeyword.None, { } word) when amount.Measure == CostZoneMeasure.Count =>
                $"{PerPermanentPartition};{DefinitionLiterals.Number(frame.Generic)};{word};{(amount.Scope == CostZoneScope.All ? All : You)}"
                + (amount.MinimumPower is { } power ? $";{DefinitionLiterals.Number(power)}" : ""),
            (CostKeyword.None, { } word) =>
                $"{TotalPartition};{(amount.Measure == CostZoneMeasure.Power ? Power : ManaValue)};{word}",
            _ => null,
        };
        // One spelling and one frame: the frame the parameters name is the frame they were read from.
        return parameters is not null && FrameOf(parameters) == frame ? parameters : null;
    }

    /// <summary>The frame the parameters name, or null when they are not exactly the ones the family writes: the reader's
    /// frame of the line the parameters stand for.</summary>
    private static CostModifierDef? FrameOf(string parameters)
    {
        var line = parameters.Split(';') switch
        {
            [UndauntedPartition] => "Undaunted",
            [AffinityPartition, var noun] when Filter(noun) is { } filter => Print(Frame(1, CostKeyword.Affinity, Own(filter))),
            [PerPermanentPartition, var number, var noun, var scope, .. var rest]
                when Number(number) is { } factor && Filter(noun) is { } filter && scope is You or All && rest.Length <= 1
                    && (rest is [] || scope == You && Number(rest[0]) is not null) =>
                Print(Frame(factor, CostKeyword.None, new CostZoneAmount(scope == All ? CostZoneScope.All : CostZoneScope.Own,
                    CostZoneMeasure.Count, filter, rest is [var power] ? Number(power) : null))),
            [TotalPartition, Power or ManaValue, var noun] when Filter(noun) is { } filter =>
                Print(Frame(1, CostKeyword.None, new CostZoneAmount(CostZoneScope.Own,
                    parameters.Split(';')[1] == Power ? CostZoneMeasure.Power : CostZoneMeasure.ManaValue, filter))),
            _ => null,
        };
        if (line is null || CostModifierFamily.ReadSpellReduction(line) is not { Amount: CostZoneAmount { Filter: var read } } frame)
            return null;
        // The noun is spelled once: the one the reader's filter prints.
        var words = parameters.Split(';');
        var spelled = words[0] switch
        {
            AffinityPartition => words[1],
            PerPermanentPartition or TotalPartition => words[2],
            _ => null,
        };
        return spelled is null || (read is not null && CostModifierFamily.Print(read) == spelled) ? frame : null;
    }

    private static CostZoneAmount Own(CostSpellFilter filter) => new(CostZoneScope.Own, CostZoneMeasure.Count, filter);

    private static CostModifierDef Frame(int generic, CostKeyword keyword, CostZoneAmount amount) =>
        new(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, generic,
            Amount: amount) { PrintedKeyword = keyword };

    private static CostSpellFilter? Filter(string noun) =>
        noun.Length > 0 && CostModifierFamily.ReadFilterWords(noun, eachSpell: false) is { } filter
        && filter is not CostSpellFilter.CreaturePower && CostModifierFamily.Print(filter) == noun && IsNoun(filter) ? filter : null;

    // What is counted is a permanent: the last word is a permanent type or a subtype, never a bare colour, a negation
    // or a spell's type (CR 110.1, 304.4, 307.4).
    private static bool IsNoun(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Both both => IsNoun(both.Right),
        CostSpellFilter.Type type => type.Value is not (CardType.Instant or CardType.Sorcery),
        CostSpellFilter.Subtype => true,
        _ => false,
    };

    private static int? Number(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
        && text == DefinitionLiterals.Number(value) ? value : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        // The whole of the frame: a frame with a source paragraph or a pip, or a count of another thing, is not this line.
        if (ability is not CostModifierDef { Amount: CostZoneAmount amount } frame || ParametersOfFrame(frame) is null) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        var filter = "";
        if (amount.Filter is { } held)
        {
            if (SpellCostReductionFamily.SourceOf(held, namespaces) is not { } written) return null;
            filter = $", {written}";
        }
        var minimum = amount.MinimumPower is { } power ? $", MinimumPower: {DefinitionLiterals.Number(power)}" : "";
        var keyword = frame.PrintedKeyword == CostKeyword.None ? "" : $" {{ PrintedKeyword = CostKeyword.{frame.PrintedKeyword} }}";
        return AbilitySourceCall.Needing(
            "WithAbility(new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller, CostCondition.Always,\n"
            + $"                CostOperation.Reduce, {DefinitionLiterals.Number(frame.Generic)}, Amount: new CostZoneAmount(CostZoneScope.{amount.Scope},\n"
            + $"                    CostZoneMeasure.{amount.Measure}{filter}{minimum})){keyword})",
            [.. namespaces]);
    }
}
