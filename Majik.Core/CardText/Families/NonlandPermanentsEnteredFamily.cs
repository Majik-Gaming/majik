using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Two or more nonland permanents entered the battlefield under your control this turn" (CR 400.7, 110.2):
/// entries are counted, so a permanent that left and came back counts again. The count is a word from two to twenty.</summary>
public sealed partial class NonlandPermanentsEnteredFamily : INodeFamily<ConditionDef.NonlandPermanentsEnteredUnderYourControl>
{
    [GeneratedRegex(@"^(?<count>[A-Z][a-z]+) or more nonland permanents entered the battlefield under your control this turn$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    public string Id => "condition.nonland-permanents-entered";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.NonlandPermanentsEnteredUnderYourControl);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 110.2", "CR 400.7", "CR 603.4"],
        Item = ConditionalSelfStaticFamily.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.NonlandPermanentsEnteredUnderYourControl? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        var count = Array.IndexOf(KeywordActionLineFamily.Words, m.Groups["count"].Value.ToLowerInvariant());
        return count < 2 ? null : new ConditionDef.NonlandPermanentsEnteredUnderYourControl(count);
    }

    public string Render(ConditionDef.NonlandPermanentsEnteredUnderYourControl node, IRenderer renderer)
    {
        var word = KeywordActionLineFamily.Words[node.AtLeast];
        return $"{char.ToUpperInvariant(word[0])}{word[1..]} or more nonland permanents entered the battlefield under your control this turn";
    }
}
