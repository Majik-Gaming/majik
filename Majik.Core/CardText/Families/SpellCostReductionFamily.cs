using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "&lt;Filter&gt; spells you cast cost {N} less to cast." and "Each spell you cast that's &lt;colors&gt; costs {N} less to
/// cast." (CR 601.2f, 118.7): a permanent of the line's controller that takes generic mana off the cost of each spell its
/// controller casts that matches the filter, while it is on the battlefield.
/// </summary>
/// <remarks>
/// The parameters are <c>amount;words</c>, with the words of the filter as the line prints them ("Dragon", "red creature",
/// "noncreature", "instant and sorcery", "Klingon spells and Warrior"), or <c>amount;each words</c> for "each spell you cast that's red or green". The
/// words are read and printed by <see cref="CostModifierFamily"/>, the one parser of these words, so the family adds the
/// line, the proof and the generator form and not a second grammar. The frame is the <see cref="CostModifierDef"/> the
/// shared calculation (<c>CostReduction.GetEffectiveCost</c>) already runs. A line that reduces the cost of every player's
/// spells, a face-down creature spell specifically, a count of what was cast, a chosen type or a duration is not this
/// family's (Majik-Gaming/majik#6547, later steps and own items).
/// </remarks>
public sealed class SpellCostReductionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "spell-cost-reduction";

    // What the filter of a reading reads from the spell: a card type, a subtype, a colour, a colour with a type,
    // a negation, a pair of either, or "each spell ... that's" (colours only). A mutation that swaps the characteristic
    // fails in its own partition.
    public const string TypePartition = "type";
    public const string SubtypePartition = "subtype";
    public const string ColorPartition = "color";
    public const string CombinedPartition = "combined";
    public const string NegatedPartition = "negated";
    public const string EitherPartition = "either";
    public const string EachSpellPartition = "each-spell";
    public const string PowerPartition = "power";

    private const string Each = "each ";

    protected override IReadOnlyList<string> RequiredWords { get; } = [" less to cast."];

    public SpellCostReductionFamily() : base(FamilyName, "CR 601.2f", "CR 118.7", "CR 109.5", "CR 205") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6547",
        Form = ProofForm.Scenarios,
        Partitions =
        [
            TypePartition, SubtypePartition, ColorPartition, CombinedPartition, NegatedPartition, EitherPartition, EachSpellPartition,
            PowerPartition, ChosenTypePartition,
        ],
        Exclusions =
        [
            new ScenarioExclusion(Scenario.Replacement,
                "CR 118.7, 601.2f, 614.1: applying a cost reduction produces no event, so nothing replaces it"),
        ],
    };

    /// <summary>The partition of a reading: what its filter reads from the spell.</summary>
    public static string PartitionOf(LineReading reading) =>
        FrameOf(reading.Parameters, out _) is { Filter: { } filter } frame ? PartitionOf(frame, filter)
            : throw new NotSupportedException($"{FamilyName} does not read {reading.Parameters}.");

    private static string PartitionOf(CostModifierDef frame, CostSpellFilter filter) => frame.EachSpell ? EachSpellPartition : filter switch
    {
        CostSpellFilter.Type => TypePartition,
        CostSpellFilter.ChosenType => ChosenTypePartition,
        CostSpellFilter.CreaturePower => PowerPartition,
        CostSpellFilter.Subtype => SubtypePartition,
        CostSpellFilter.Color => ColorPartition,
        CostSpellFilter.Except => NegatedPartition,
        CostSpellFilter.Either => EitherPartition,
        CostSpellFilter.Both => CombinedPartition,
        _ => throw new NotSupportedException($"No partition for {filter}."),
    };

    // "Spells you cast of the chosen type cost {N} less to cast.": the card type chosen as it entered (CR 607.2d).
    private const string OfChosenType = "of the chosen type";
    public const string ChosenTypePartition = "chosen-type";

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (CostModifierFamily.ReadChosenType(text) is { } chosen)
            return card is not null && AsEntersChoiceFamily.ChoosesOnce(card, AsEntersChoiceFamily.CardTypeWords)
                ? new LineReading(Name, $"{chosen.Generic.ToString(CultureInfo.InvariantCulture)};{OfChosenType}") : null;
        if (CostModifierFamily.ReadSpellsYouCast(text, out var repeatsNoun) is not { Filter: { } filter } frame) return null;
        // The render is the independent check: a line the frame does not print back word for word is not this family's.
        if (CostModifierFamily.RenderSpellsYouCast(frame, repeatsNoun) != text) return null;
        var words = CostModifierFamily.PrintSpellNounWords(filter, repeatsNoun);
        return new LineReading(Name, $"{frame.Generic.ToString(CultureInfo.InvariantCulture)};{(frame.EachSpell ? Each : "")}{words}");
    }

    protected override string? PrintLine(LineReading reading) => FrameOf(reading.Parameters, out var repeatsNoun) is not { } frame ? null
        : frame.Filter is CostSpellFilter.ChosenType
            ? $"Spells you cast of the chosen type cost {{{frame.Generic.ToString(CultureInfo.InvariantCulture)}}} less to cast."
            : CostModifierFamily.RenderSpellsYouCast(frame, repeatsNoun);

    /// <summary>The one <see cref="CostModifierDef"/> of the line: a permanent of the controller that reduces, whatever is cast.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null && FrameOf(reading.Parameters, out _) is { } frame
            ? Seq.Of<AbilityDef>(frame)
            : null;

    /// <summary>The frame the parameters name, or null when they are not exactly the ones the family writes.</summary>
    private static CostModifierDef? FrameOf(string parameters, out bool repeatsNoun)
    {
        repeatsNoun = false;
        if (parameters.Split(';') is not [var amountText, var words]) return null;
        if (words == OfChosenType)
            return int.TryParse(amountText, NumberStyles.None, CultureInfo.InvariantCulture, out var less) && less > 0
                && amountText == less.ToString(CultureInfo.InvariantCulture) ? Frame(less, new CostSpellFilter.ChosenType(), eachSpell: false) : null;
        var each = words.StartsWith(Each, StringComparison.Ordinal);
        if (each) words = words[Each.Length..];
        if (!int.TryParse(amountText, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) || amount < 1
            || amountText != amount.ToString(CultureInfo.InvariantCulture) || words.Length == 0
            || CostModifierFamily.ReadSpellNounWords(words, each, out repeatsNoun) is not { } filter)
            return null;
        var frame = Frame(amount, filter, each);
        // One spelling for one frame: the parameters a reading cites are the ones the frame prints.
        return CostModifierFamily.PrintSpellNounWords(filter, repeatsNoun) == words ? frame : null;
    }

    private static CostModifierDef Frame(int amount, CostSpellFilter filter, bool eachSpell) =>
        new(ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, amount, filter)
        { EachSpell = eachSpell };

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        // The whole of the frame: a frame with a source paragraph, a pip, an amount or a keyword is not this line, and a filter
        // the line has no words for (a chosen type, a supertype) is none of this family's.
        if (ability is not CostModifierDef { Filter: { } filter } frame) return null;
        var namespaces = new SortedSet<string>(StringComparer.Ordinal);
        if (SourceOf(filter, namespaces) is not { } written
            || !UsesEstablishedForm(frame, filter))
            return null;
        return AbilitySourceCall.Needing(
            "WithAbility(new CostModifierDef(ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always,\n"
            + $"                CostOperation.Reduce, {frame.Generic.ToString(CultureInfo.InvariantCulture)}, {written}){(frame.EachSpell ? " { EachSpell = true }" : "")})",
            [.. namespaces]);
    }

    // The chosen type has a sentence of its own, which the other filters' words do not print.
    internal static bool UsesEstablishedForm(CostModifierDef frame, CostSpellFilter filter) =>
        filter is CostSpellFilter.ChosenType ? frame == Frame(frame.Generic, filter, eachSpell: false) :
        frame == Frame(frame.Generic, filter, frame.EachSpell)
        && FrameOf($"{frame.Generic.ToString(CultureInfo.InvariantCulture)};{(frame.EachSpell ? Each : "")}{CostModifierFamily.Print(filter)}", out _) == frame;

    internal static string? SourceOf(CostSpellFilter filter, ISet<string> namespaces)
    {
        switch (filter)
        {
            case CostSpellFilter.Type type:
                namespaces.Add("Majik.Core.Cards.Types");
                return $"new CostSpellFilter.Type(CardType.{type.Value})";
            case CostSpellFilter.CreaturePower { Bound: { AtLeast: true } bound }:
                namespaces.Add("Majik.Core.Targeting");
                return $"new CostSpellFilter.CreaturePower(new ObjectFilter.PowerCompared({bound.Value.ToString(CultureInfo.InvariantCulture)}, AtLeast: true))";
            case CostSpellFilter.CreatureTotalPowerToughnessAtMost size:
                return $"new CostSpellFilter.CreatureTotalPowerToughnessAtMost({size.Maximum.ToString(CultureInfo.InvariantCulture)})";
            case CostSpellFilter.Subtype subtype:
                namespaces.Add("Majik.Core.Cards.Types");
                return $"new CostSpellFilter.Subtype(CardSubtype.{subtype.Value})";
            case CostSpellFilter.Supertype supertype:
                namespaces.Add("Majik.Core.Cards.Types");
                return $"new CostSpellFilter.Supertype(CardSupertype.{supertype.Value})";
            case CostSpellFilter.ChosenType:
                return "new CostSpellFilter.ChosenType()";
            case CostSpellFilter.Multicolored:
                return "new CostSpellFilter.Multicolored()";
            case CostSpellFilter.Monocolored:
                return "new CostSpellFilter.Monocolored()";
            case CostSpellFilter.Historic:
                return "new CostSpellFilter.Historic()";
            case CostSpellFilter.PermanentCard:
                return "new CostSpellFilter.PermanentCard()";
            case CostSpellFilter.Keyword keyword:
                namespaces.Add("Majik.Core.Targeting");
                return $"new CostSpellFilter.Keyword((ObjectFilter.WithKeyword)ObjectFilter.HasKeyword({DefinitionLiterals.Literal(keyword.Required.Keyword)}))";
            case CostSpellFilter.Color color:
                namespaces.Add("Majik.Core.ValueObjects");
                return $"new CostSpellFilter.Color(ManaColor.{color.Value})";
            case CostSpellFilter.Except except:
                return SourceOf(except.Filter, namespaces) is { } inner ? $"new CostSpellFilter.Except({inner})" : null;
            case CostSpellFilter.Both both:
                return SourceOf(both.Left, namespaces) is { } left && SourceOf(both.Right, namespaces) is { } right
                    ? $"new CostSpellFilter.Both({left}, {right})" : null;
            case CostSpellFilter.Either either:
                return SourceOf(either.Left, namespaces) is { } first && SourceOf(either.Right, namespaces) is { } second
                    ? $"new CostSpellFilter.Either({first}, {second}, {(either.UsesAnd ? "true" : "false")})" : null;
            default:
                return null;
        }
    }
}
