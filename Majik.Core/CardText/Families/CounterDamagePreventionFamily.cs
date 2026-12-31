using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>CR 615.5 and 615.12. One counter or a counter per point, optionally while that counter remains.</summary>
public sealed partial class CounterDamagePreventionFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "counter-damage-prevention";
    public CounterDamagePreventionFamily() : base(FamilyName, "CR 615.5", "CR 615.12") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348938695" };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["prevent that damage", "+1/+1 counter"];

    [GeneratedRegex(@"\AIf (?<recipient>damage would be dealt to this creature|this creature would be dealt damage)(?<guard> while it has a \+1/\+1 counter on it)?, prevent that damage(?<join>\. Remove | and remove )(?<amount>a \+1/\+1 counter|that many \+1/\+1 counters) from (?<subject>this creature|it)\.\z", RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        LineText.IsA(card, "Creature") && ReadFrame(text) is not null
            ? new(Name, text.Replace(",", "%2C", StringComparison.Ordinal)) : null;

    protected override string? PrintLine(LineReading reading)
    {
        var text = reading.Parameters.Replace("%2C", ",", StringComparison.Ordinal);
        return ReadFrame(text) is not null ? text : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is { } text && ReadFrame(text) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static CounterDamagePreventionDef? ReadFrame(string text)
    {
        var match = Printed().Match(text);
        if (!match.Success) return null;
        var groups = match.Groups;
        return new(groups["guard"].Success, groups["amount"].Value.StartsWith("that many", StringComparison.Ordinal),
            groups["join"].Value[0] == '.', groups["recipient"].Value[0] == 't'
                ? "this creature would be dealt damage/" + groups["subject"].Value : groups["subject"].Value);
    }

    private static string TextOf(CounterDamagePreventionDef frame)
    {
        var reference = frame.Recipient.Split('/');
        var recipient = reference.Length == 1 ? "damage would be dealt to this creature" : reference[0];
        var condition = frame.RequiresCounter ? " while it has a +1/+1 counter on it" : "";
        var join = frame.SeparateSentence ? ". Remove " : " and remove ";
        var amount = frame.PerPoint ? "that many +1/+1 counters" : "a +1/+1 counter";
        return $"If {recipient}{condition}, prevent that damage{join}{amount} from {reference[^1]}.";
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is CounterDamagePreventionDef frame ? TextOf(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is CounterDamagePreventionDef frame
            ? new($"WithAbility({frame.SourceIn(new DefinitionSourceWriter(cardName))})") : null;
}
