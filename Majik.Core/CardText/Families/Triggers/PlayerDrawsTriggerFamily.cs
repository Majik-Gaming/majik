using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever [you|an opponent|a player] draws a card" and "Whenever [you draw your|an opponent draws their|a player
/// draws their] second card each turn" (CR 121.1, 121.2, 603.2), the number second to fifth.</summary>
public sealed class PlayerDrawsTriggerFamily : INodeFamily<TriggerDef.PlayerDraws>
{
    private const string Whenever = "Whenever ";

    private static readonly (TriggerPlayer Who, string Draws, string Whose)[] Subjects =
    [
        (TriggerPlayer.You, "you draw ", "your"),
        (TriggerPlayer.AnOpponent, "an opponent draws ", "their"),
        (TriggerPlayer.APlayer, "a player draws ", "their"),
    ];

    private static readonly (int Nth, string Word)[] Ordinals = [(2, "second"), (3, "third"), (4, "fourth"), (5, "fifth")];

    public string Id => "trigger.player-draws";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.PlayerDraws);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 121.1", "CR 121.2", "CR 603.2", "CR 603.3a");

    public TriggerDef.PlayerDraws? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Whenever, StringComparison.Ordinal) || !text.Contains(" draw", StringComparison.Ordinal))
            return null;
        foreach (var (who, _, _) in Subjects)
        {
            if (text == Print(new(who))) return new(who);
            foreach (var (nth, _) in Ordinals)
                if (text == Print(new(who, nth))) return new(who, nth);
        }

        return null;
    }

    public string Render(TriggerDef.PlayerDraws node, IRenderer renderer) => Print(node);

    private static string Print(TriggerDef.PlayerDraws node) => Whenever + WordsOf(node);

    internal static string WordsOf(TriggerDef.PlayerDraws node)
    {
        var (_, draws, whose) = Array.Find(Subjects, subject => subject.Who == node.Who);
        return node.Nth is { } nth
            ? $"{draws}{whose} {Array.Find(Ordinals, ordinal => ordinal.Nth == nth).Word} card each turn"
            : draws + "a card";
    }
}
