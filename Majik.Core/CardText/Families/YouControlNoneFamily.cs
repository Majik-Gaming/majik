using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You control no other creatures": the player controls no permanent the noun names besides the judged one.
/// </summary>
public sealed partial class YouControlNoneFamily : INodeFamily<ConditionDef.YouControlNone>
{
    private const string No = "You control no ";
    private const string Untapped = "an untapped ";

    [GeneratedRegex(@"^You control no other (?<noun>[A-Za-z]+)s$")]
    private static partial Regex Printed();

    public string Id => "condition.you-control-none";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.YouControlNone);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 109.5", "CR 604.1"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.YouControlNone? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m)
        {
            if (!phrase.Text.StartsWith(No, StringComparison.Ordinal)) return null;
            var plural = phrase.Text[No.Length..];
            if (plural.StartsWith("untapped ", StringComparison.Ordinal) && plural.EndsWith('s'))
            {
                var singular = plural.EndsWith(" Plains", StringComparison.Ordinal) ? plural : plural[..^1];
                if (PermanentNounFamily.ReadWords("an " + singular) is { } untapped) return new(untapped);
            }
            return AffectedGroupFamily.ReadSweepGroup("all " + plural) is { Filter: ZoneSelector zone, ManaValue: null }
                && Effects.LiveDefinition.NeedsNoSource(zone.Filter) ? new(zone.Filter) : null;
        }
        return grammar.Read<ObjectFilter>(NodeKind.Filter, phrase with { Text = $"another {m.Groups["noun"].Value}" }) is { } filter
            ? new ConditionDef.YouControlNone(filter)
            : null;
    }

    public string Render(ConditionDef.YouControlNone node, IRenderer renderer)
    {
        if (PermanentNounFamily.Print(node.Filter) is { } singular && singular.StartsWith(Untapped, StringComparison.Ordinal))
            return No + singular["an ".Length..] + (singular.EndsWith(" Plains", StringComparison.Ordinal) ? "" : "s");
        if (Effects.LiveDefinition.NeedsNoSource(node.Filter)
            && AffectedGroupFamily.PrintSweepGroup(new Affected.Each(Selector.Permanents(node.Filter))) is { } all
            && all.StartsWith("all ", StringComparison.Ordinal))
            return No + all[4..];
        var another = renderer.Render(NodeKind.Filter, node.Filter);
        return $"You control no other {another["another ".Length..]}s";
    }
}
