using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Cards.Types;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "It's equipped", "it's enchanted": an Equipment or an Aura is attached to the judged permanent.
/// </summary>
public sealed partial class ItHasAttachedFamily : INodeFamily<ConditionDef.HasAttached>
{
    [GeneratedRegex(@"^It's (?<word>equipped|enchanted)$")]
    private static partial Regex Printed();

    public string Id => "condition.it-has-attached";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.HasAttached);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 301.5", "CR 303.4b"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.HasAttached? Read(Phrase phrase, IGrammar grammar) =>
        Printed().Match(phrase.Text) is { Success: true } m
            ? new ConditionDef.HasAttached(m.Groups["word"].Value == "equipped" ? CardSubtype.Equipment : CardSubtype.Aura)
            : null;

    public string Render(ConditionDef.HasAttached node, IRenderer renderer) => node.Attachment switch
    {
        CardSubtype.Equipment => "It's equipped",
        CardSubtype.Aura => "It's enchanted",
        var other => throw new InvalidOperationException($"No printed word for an attached {other}."),
    };
}
