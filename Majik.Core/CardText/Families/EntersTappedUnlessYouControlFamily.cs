using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// "This land enters tapped unless you control [what]." (CR 614.1c, 614.12): a land that enters untapped when its
/// controller has the permanents named. The parameters are the two basic land types of a check land ("Mountain or
/// Plains"), or the words after "you control" as printed: "a Swamp", "a legendary creature", "three or more other
/// Forests". The permanents are read by the shared "you control" conditions, so a noun has one reading. The entering
/// land is never counted (CR 614.12); a type is a subtype, so a nonbasic land that has one counts (CR 205.3i, 305.7).
/// The land counts ("two or more other lands", "basic lands") are their own families'.
/// </summary>
public sealed partial class EntersTappedUnlessYouControlFamily()
    : WholeLineFamily("enters-tapped-unless-you-control", "CR 614.1c", "CR 305.6"), IAbilitySourceWriter
{
    private const string Head = "This land enters tapped unless you control ";
    private const string Asked = "You control ";
    private const string Others = " or more other ";
    private static readonly ObjectFilter Lands = ObjectFilter.Is(CardType.Land);

    private static readonly Regex Pair = new($@"^an? ({BasicLandWords.Pattern}) or an? ({BasicLandWords.Pattern})$",
        RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new($@"^({BasicLandWords.Pattern}) or ({BasicLandWords.Pattern})$", RegexOptions.CultureInvariant);

    protected override IReadOnlyList<string> RequiredWords { get; } = [Head];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith(Head, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var words = text[Head.Length..^1];
        if (Pair.Match(words) is { Success: true } pair)
        {
            var named = $"{pair.Groups[1].Value} or {pair.Groups[2].Value}";
            return pair.Groups[1].Value != pair.Groups[2].Value && PrintPair(named) == text ? new(Name, named) : null;
        }

        return Condition(words, card) is null ? null : new(Name, words);
    }

    protected override string? PrintLine(LineReading reading) =>
        PrintPair(reading.Parameters) ?? (Condition(reading.Parameters, null) is null ? null : $"{Head}{reading.Parameters}.");

    private static string? PrintPair(string parameters) =>
        Parameters.Match(parameters) is { Success: true } m && m.Groups[1].Value != m.Groups[2].Value
            ? $"{Head}{LineText.Article(m.Groups[1].Value)} {m.Groups[1].Value} or {LineText.Article(m.Groups[2].Value)} {m.Groups[2].Value}."
            : null;

    // "a Swamp" and "three or more other Forests" as the condition on the permanents, or null. "Other" is the entering
    // land, which is never counted anyway; without it a count is not one these lines print.
    private static PermanentsControlled? Condition(string words, CardEntity? card)
    {
        if (words.StartsWith("a ", StringComparison.Ordinal) || words.StartsWith("an ", StringComparison.Ordinal))
            return ConditionPhrases.Condition($"you control {words}", card) is ConditionDef.YouControl one
                ? new(CountedControl.You, 1, one.Filter) : null;

        var at = words.IndexOf(Others, StringComparison.Ordinal);
        return at > 0
            && ConditionPhrases.Condition($"you control {words[..at]} or more {words[(at + Others.Length)..]}", card)
                is ConditionDef.YouControlAtLeast several && several.Filter != Lands
            ? new(CountedControl.You, several.Count, several.Filter) : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (TryRender(reading) is null) return null;

        if (Parameters.Match(reading.Parameters) is { Success: true } types)
            return Seq.Of<AbilityDef>(Ability(Enum.Parse<CardSubtype>(types.Groups[1].Value), Enum.Parse<CardSubtype>(types.Groups[2].Value)));

        return Seq.Of<AbilityDef>(new EntersTappedUnlessDef(Condition(reading.Parameters, null)!));
    }

    /// <summary>The frame of a check land that names these two types, in this order.</summary>
    public static EntersTappedUnlessDef Ability(CardSubtype first, CardSubtype second) =>
        new(new PermanentsControlled(CountedControl.You, 1, ObjectFilter.Is(first) | ObjectFilter.Is(second)));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not EntersTappedUnlessDef { Condition: PermanentsControlled { Whose: CountedControl.You, AtMost: false } condition }
            || !IsPair(condition) && !IsNamed(condition)) return null;

        var filter = TargetSpecSource.WriteFilter(condition.Filter);
        return filter is null ? null : AbilitySourceCall.Needing(
            "WithAbility(new EntersTappedUnlessDef(new Effects.PermanentsControlled(Effects.CountedControl.You, "
            + $"{DefinitionLiterals.Number(condition.Count)}, {filter})))",
            "Majik.Core.Targeting", "Majik.Core.Cards.Types");
    }

    private static bool IsPair(PermanentsControlled condition) => condition.Count == 1
        && BasicLandManaColors.Types.Any(first => BasicLandManaColors.Types.Any(second =>
            first != second && condition.Filter == (ObjectFilter.Is(first) | ObjectFilter.Is(second))));

    // The words the condition prints as must read back to the same condition here: a land count is not this family's.
    private static bool IsNamed(PermanentsControlled condition)
    {
        if (condition.Count < 1) return false;
        ConditionDef asked = condition.Count == 1
            ? new ConditionDef.YouControl(condition.Filter) : new ConditionDef.YouControlAtLeast(condition.Count, condition.Filter);
        string printed;
        try { printed = Grammar.Engine.Start(null).Render(NodeKind.Condition, asked); }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }

        var words = printed[Asked.Length..];
        if (condition.Count > 1) words = words.Replace(" or more ", Others, StringComparison.Ordinal);
        return Condition(words, null) == condition;
    }
}
