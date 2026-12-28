using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 602.5, 605.3a. A land can tap for its printed colors on the turn it entered, or if its controller
/// meets the stated alternative. Its mana abilities use the same payment projection as other restricted mana abilities.</summary>
public sealed class RecentEntryManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "recent-entry-mana";
    private const string Prefix = "{T}: Add ";
    private const string Restriction = " Activate only if ";
    private const string Alternative = " or if ";
    private static readonly TapForManaFamily Tap = new();
    private static readonly CardEntity Land = new() { TypeLine = "Land" };

    public RecentEntryManaFamily() : base(FamilyName, "CR 400.7", "CR 602.5", "CR 605.3a")
        => Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350972447",
            Form = ProofForm.PerCardGames,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [Prefix, " entered this turn", Restriction];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        (card is null || LineText.IsA(card, "Land")) && ReadFrame(text) is not null
            ? new LineReading(Name, text.Replace(",", "%2C", StringComparison.Ordinal)) : null;

    protected override string? PrintLine(LineReading reading) =>
        ReadFrame(reading.Parameters.Replace("%2C", ",", StringComparison.Ordinal)) is { } frame ? Words(frame) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is { } text && ReadFrame(text) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static TapManaDef? ReadFrame(string text)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var at = text.IndexOf(Restriction, StringComparison.Ordinal);
        if (at < 0 || Tap.Read(null, text[..at]) is not { } reading
            || Tap.Define(reading) is not [TapManaDef { IsPlainTap: true } tap]) return null;

        var conditions = text[(at + Restriction.Length)..^1].Split(Alternative);
        if (conditions.Length is not (1 or 2)
            || ConditionPhrases.Condition(conditions[0], Land) is not ConditionDef.SourceEnteredThisTurn entry) return null;
        var condition = conditions.Length == 1 ? (ConditionDef)entry
            : ConditionPhrases.Condition(conditions[1], Land) is ConditionDef.YouControl control
                ? new ConditionDef.EntryOrControl(entry, control) : null;
        if (condition is null) return null;
        var frame = tap with { ActivationCondition = condition };
        return Words(frame) == text ? frame : null;
    }

    private static string? Words(TapManaDef frame)
    {
        var plain = frame with { ActivationCondition = null };
        if (!plain.IsPlainTap || plain.SacrificeSelf) return null;
        var outputs = frame.Outputs.Select(LineText.Letters).ToArray();
        var options = outputs.SequenceEqual(TapForManaFamily.AnyColor) ? "any color" : string.Join(" or ", outputs);
        if (Tap.TryRender(new LineReading(Tap.Name, options)) is not { } mana) return null;

        var renderer = Grammar.Engine.Start();
        string Clause(ConditionDef condition) => SliceInfo.Lower(renderer.Render(NodeKind.Condition, condition));
        return frame.ActivationCondition switch
        {
            ConditionDef.SourceEnteredThisTurn entry => $"{mana}{Restriction}{Clause(entry)}.",
            ConditionDef.EntryOrControl either => $"{mana}{Restriction}{Clause(either.Entry)}{Alternative}{Clause(either.Control)}.",
            _ => null,
        };
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { ActivationCondition: { } condition } tap || Words(tap) is not { } words
            || ReadFrame(words) != tap) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var outputs = string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal));
        return writer.Condition(condition) is { } source ? AbilitySourceCall.Needing(
            $"WithAbility(new TapManaDef(Seq.Of({outputs}), ActivationCondition: {source}))", [.. writer.Namespaces]) : null;
    }
}
