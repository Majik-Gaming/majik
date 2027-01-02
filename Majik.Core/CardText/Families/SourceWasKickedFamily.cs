using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The intervening condition refers to a price printed on the same object (CR 603.4, 702.33e, 702.166b).</summary>
public sealed class SourceWasKickedFamily : INodeFamily<ConditionDef.SourceWasKicked>
{
    private const string Printed = "It was kicked";
    private const string Bargained = "It was bargained";

    public string Id => "condition.source-was-kicked";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.SourceWasKicked);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 400.7d", "CR 603.4", "CR 702.33e", "CR 702.166b"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984695",
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.SourceWasKicked? Read(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Card is not { Name.Length: > 0, Faces.Count: 0 } card) return null;
        if (phrase.Text == Bargained) return OptionalCastPriceFamily.PrintsBargain(card)
            ? new ConditionDef.SourceWasKicked(card.Name) { LinkedPrice = OptionalPriceKind.Bargain } : null;
        var pronoun = phrase.Text is "He was kicked" or "She was kicked" ? phrase.Text[..phrase.Text.IndexOf(' ')] : null;
        if (pronoun is null && phrase.Text != Printed && !phrase.Text.StartsWith(Printed + " ", StringComparison.Ordinal))
            return null;
        var kickers = PrintedLines.Of(card).Where(line => LineText.IsUnconditional(line) && line.Face is null)
            .SelectMany(line => KickerKeywordFamily.ReadKickers(line.RecordText)).ToArray();
        if (kickers.Length == 0) return null;
        var condition = new ConditionDef.SourceWasKicked(card.Name);
        if (pronoun is not null || phrase.Text == Printed) return condition with { Pronoun = pronoun };
        if (phrase.Text == Printed + " twice" && (kickers.Length > 1 || kickers[0].Repeatable))
            return condition with { ExactCount = 2 };

        const string linked = Printed + " with its ";
        const string suffix = " kicker";
        if (kickers.Length != 2 || !phrase.Text.StartsWith(linked, StringComparison.Ordinal)
            || !phrase.Text.EndsWith(suffix, StringComparison.Ordinal)) return null;
        var price = phrase.Text[linked.Length..^suffix.Length];
        var index = Array.FindIndex(kickers, kicker => kicker.ManaText == price);
        return index >= 0 && Array.FindLastIndex(kickers, kicker => kicker.ManaText == price) == index
            ? condition with { KickerIndex = index, KickerPrice = price } : null;
    }

    public string Render(ConditionDef.SourceWasKicked node, IRenderer renderer) =>
        node.LinkedPrice == OptionalPriceKind.Bargain ? Bargained : node.KickerPrice is { } price
        ? $"{Printed} with its {price} kicker"
        : node.ExactCount == 2 ? Printed + " twice" : node.Pronoun is { } pronoun ? pronoun + " was kicked" : Printed;
}
