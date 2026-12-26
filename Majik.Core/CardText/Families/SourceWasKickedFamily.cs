using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The intervening condition refers to the kicker printed on the same object (CR 603.4, 702.33e).</summary>
public sealed class SourceWasKickedFamily : INodeFamily<ConditionDef.SourceWasKicked>
{
    private const string Printed = "It was kicked";

    public string Id => "condition.source-was-kicked";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.SourceWasKicked);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 400.7d", "CR 603.4", "CR 702.33e"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984695",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.SourceWasKicked? Read(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Text != Printed || phrase.Card is not { Name.Length: > 0, Faces.Count: 0 } card) return null;

        var hasKicker = false;
        foreach (var line in PrintedLines.Of(card))
        {
            if (!LineText.IsUnconditional(line) || line.Face is not null) continue;
            if (line.RecordText.StartsWith("Multikicker", StringComparison.Ordinal)) return null;
            if (!line.RecordText.StartsWith("Kicker", StringComparison.Ordinal)) continue;
            if (hasKicker || KickerKeywordFamily.Cost(line.RecordText) is null) return null;
            hasKicker = true;
        }

        return hasKicker ? new ConditionDef.SourceWasKicked(card.Name) : null;
    }

    public string Render(ConditionDef.SourceWasKicked node, IRenderer renderer) => Printed;
}
