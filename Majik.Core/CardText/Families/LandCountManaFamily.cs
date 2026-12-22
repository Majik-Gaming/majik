using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 109.5, 602.5b, 605.3a. A land's fixed tap mana limited by its controller's land count.</summary>
public sealed class LandCountManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "land-count-mana";
    internal const string Restriction = ". Activate only if you control ";
    private const string Prefix = "{T}: Add ";
    private const string Tail = " or more lands.";
    private static readonly Regex Paragraph = new(
        @"\{T\}: Add (?<mana>(?:\{[WUBRGC]\})+)\. Activate only if you control (?<count>two|three|four|five) or more lands\.",
        RegexOptions.CultureInvariant);
    private static readonly Regex Mana = new(@"^[WUBRGC]+\z", RegexOptions.CultureInvariant);
    private static readonly ObjectFilter Lands = ObjectFilter.Is(CardType.Land);

    public LandCountManaFamily() : base(FamilyName, "CR 109.5", "CR 602.5b", "CR 605.3a", "CR 613.1d") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348941405" };

    // A scoped occurrence of these supported words must never become unrestricted mana via a partial raw match.
    internal static bool ContainsRestrictedTapMana(string line) => Paragraph.IsMatch(line);

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null && LineText.IsA(card, "Land") ? ReadLine(text, card) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith(Tail, StringComparison.Ordinal)) return null;
        var match = Paragraph.Match(text);
        return match.Success && match.Index == 0 && match.Length == text.Length
            && LineText.NumberOf(match.Groups["count"].Value) is > 1 and var count
            ? new LineReading(Name, Parameters(LineText.Letters(match.Groups["mana"].Value), count)) : null;
    }

    protected override string? PrintLine(LineReading reading) => ReadParameters(reading) is { } parts
        ? Prefix + LineText.Symbols(parts.Mana) + Restriction + LineText.NumberWord(parts.Count) + Tail : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => ReadParameters(reading) is { } parts
        ? Seq.Of<AbilityDef>(Frame(parts.Mana, parts.Count)) : null;

    private static string Parameters(string mana, int count) => FormattableString.Invariant($"{mana};{count}");

    private static (string Mana, int Count)? ReadParameters(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null }
        && reading.Parameters.Split(';') is [var mana, var number] && Mana.IsMatch(mana)
        && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
        && count > 1 && LineText.NumberWord(count) is not null && Parameters(mana, count) == reading.Parameters
            ? (mana, count) : null;

    private static TapManaDef Frame(string mana, int count) =>
        new(Seq.Of(LineText.Symbols(mana)), ActivationCondition: new ConditionDef.YouControlAtLeast(count, Lands));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Outputs.Count: 1, ActivationCondition: ConditionDef.YouControlAtLeast condition } frame
            || condition.Count < 2 || LineText.NumberWord(condition.Count) is null) return null;
        var mana = LineText.Letters(frame.Outputs[0]);
        if (!Mana.IsMatch(mana) || frame != Frame(mana, condition.Count)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var source = writer.Condition(condition);
        return source is null ? null : AbilitySourceCall.Needing(
            $"WithAbility(new TapManaDef(Seq.Of({DefinitionLiterals.Literal(frame.Outputs[0])}), ActivationCondition: {source}))",
            [.. writer.Namespaces]);
    }
}
