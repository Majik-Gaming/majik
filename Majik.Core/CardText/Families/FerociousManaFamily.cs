using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 207.2c, 602.5b, 605.3a. Fixed tap mana with the Ferocious activation restriction.</summary>
public sealed class FerociousManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "ferocious-mana";
    internal const string Heading = "Ferocious — ";
    private const string Prefix = Heading + "{T}: Add ";
    private const string Tail = ". Activate only if you control a creature with power 4 or greater.";
    private static readonly Regex Symbols = new(@"^(?:\{[WUBRGC]\})+\z", RegexOptions.CultureInvariant);
    private static readonly Regex Parameters = new(@"^[WUBRGC]+\z", RegexOptions.CultureInvariant);
    private static readonly ConditionDef.YouControl Condition = new(
        ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4));

    public FerociousManaFamily() : base(FamilyName, "CR 207.2c", "CR 602.5b", "CR 605.3a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348448926" };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null ? ReadLine(text, card) : null;

    private static bool IsPrintedForm(string text) => text.StartsWith(Prefix, StringComparison.Ordinal)
        && text.EndsWith(Tail, StringComparison.Ordinal) && text.Length > Prefix.Length + Tail.Length
        && Symbols.IsMatch(text[Prefix.Length..^Tail.Length]);

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        IsPrintedForm(text) ? new LineReading(Name, LineText.Letters(text[Prefix.Length..^Tail.Length])) : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && Parameters.IsMatch(reading.Parameters)
            ? Prefix + LineText.Symbols(reading.Parameters) + Tail : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(Frame(reading.Parameters)) : null;

    private static TapManaDef Frame(string mana) =>
        new(Seq.Of(LineText.Symbols(mana)), ActivationCondition: Condition);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Outputs.Count: 1, HoldsSource: false } frame) return null;
        var mana = LineText.Letters(frame.Outputs[0]);
        if (!Parameters.IsMatch(mana) || frame != Frame(mana)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var condition = writer.Condition(Condition);
        return condition is null ? null : AbilitySourceCall.Needing(
            $"WithAbility(new TapManaDef(Seq.Of({DefinitionLiterals.Literal(frame.Outputs[0])}), ActivationCondition: {condition}))",
            [.. writer.Namespaces]);
    }
}
