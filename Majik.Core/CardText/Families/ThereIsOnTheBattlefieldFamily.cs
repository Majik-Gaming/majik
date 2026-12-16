using System.Text.RegularExpressions;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"There is a Mountain on the battlefield", "there's another creature on the battlefield": some permanent of
/// any player is what the noun names; "another" leaves the judged permanent out.</summary>
public sealed partial class ThereIsOnTheBattlefieldFamily : INodeFamily<ConditionDef.ThereIsOnTheBattlefield>
{
    [GeneratedRegex(@"^There(?<verb>'s| is) (?<noun>(?:an?|another) .+) on the battlefield$")]
    private static partial Regex Printed();

    public string Id => "condition.there-is-on-the-battlefield";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.ThereIsOnTheBattlefield);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 604.1"],
        Item = ConditionPhrases.AttackItem,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.ThereIsOnTheBattlefield? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        return grammar.Read<ObjectFilter>(NodeKind.Filter, phrase with { Text = m.Groups["noun"].Value }) is { } filter
            ? new ConditionDef.ThereIsOnTheBattlefield(filter, m.Groups["verb"].Value == "'s")
            : null;
    }

    public string Render(ConditionDef.ThereIsOnTheBattlefield node, IRenderer renderer) =>
        $"There{(node.Contracted ? "'s" : " is")} {renderer.Render(NodeKind.Filter, node.Filter)} on the battlefield";
}
