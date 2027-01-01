using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever [a player] draws a card" (CR 121.2, 603.2). "That player" is the drawer where the words name another
/// than "you". A token the instruction makes is no draw.</summary>
internal sealed class PlayerDrawsRow : WatchedTriggerEventRow<TriggerDef.PlayerDraws>
{
    internal override string Id => "player-draws";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source
        | TriggerOffer.SourcePermanent | TriggerOffer.Once
        | (((TriggerDef.PlayerDraws)trigger).Who == TriggerPlayer.You ? TriggerOffer.None : TriggerOffer.Player);

    internal override IEnumerable<TriggerDef> Examples => PlayerDrawsTriggerFamily.Events();

    protected override string SourceIn(TriggerDef.PlayerDraws draws, DefinitionSourceWriter writer) =>
        $"new TriggerDef.PlayerDraws(TriggerPlayer.{draws.Who}"
        + (draws.Nth is { } nth ? $", {nth})" : draws.ExceptFirstInDrawStep ? ", exceptFirstInDrawStep: true)" : ")");

    // CR 121.2, 603.2, 704.5b: a group draw after an unnumbered draw can keep firing until a library runs out.
    // Even "you draw, each opponent draws" feeds a second copy controlled by an opponent, which feeds the first.
    // A numbered draw happens at most once for each player each turn.
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) =>
        trigger is TriggerDef.PlayerDraws { Nth: null } draws && Draws(effect, draws.Who);

    private static bool Draws(EffectDef effect, TriggerPlayer watched) =>
        (effect is EffectDef.Draw or EffectDef.DiscardThenDrawThatMany or EffectDef.DrawIfYouDoDiscard or EffectDef.OptionalDiscardDraw)
            && watched != TriggerPlayer.AnOpponent
        || watched != TriggerPlayer.AnOpponent && effect is EffectDef.KeywordAction keyword
            && KeywordActionCase.Of(keyword.Action).DrawsForController(keyword)
        || effect is EffectDef.PlayersDraw { Who: Drawers.Each or Drawers.TriggeringPlayer or Drawers.Target or Drawers.YouAnd }
        || effect is EffectDef.Sequence sequence && sequence.Steps.Any(step => Draws(step, watched))
        || effect is EffectDef.RevealTopBatch reveal && Draws(reveal.Then, watched)
        || effect is EffectDef.WhereX bound && Draws(bound.Then, watched)
        || effect is EffectDef.InsteadIf choice && (Draws(choice.Usually, watched) || Draws(choice.Instead, watched))
        || effect is EffectDef.Conditional conditional && Draws(conditional.Then, watched)
        || effect is EffectDef.MayPay paid && (paid.Then is { } benefit && Draws(benefit, watched)
            || paid.Otherwise is { } consequence && Draws(consequence, watched));
}

/// <summary>"Whenever [you|an opponent|a player] draws a card", the same "except the first one [they] draw in each of
/// [their] draw steps" (CR 504.1), and "Whenever [you draw your|an opponent draws their|a player draws their] second card
/// each turn" (CR 121.1, 121.2, 603.2), the number second to fifth.</summary>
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

    internal static IEnumerable<TriggerDef.PlayerDraws> Events()
    {
        foreach (var (who, _, _) in Subjects)
        {
            yield return new(who);
            yield return new(who, exceptFirstInDrawStep: true);
            foreach (var (nth, _) in Ordinals) yield return new(who, nth);
        }
    }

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
            if (text == Print(new(who, exceptFirstInDrawStep: true))) return new(who, exceptFirstInDrawStep: true);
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
        if (node.Nth is { } nth) return $"{draws}{whose} {Array.Find(Ordinals, ordinal => ordinal.Nth == nth).Word} card each turn";
        if (!node.ExceptFirstInDrawStep) return draws + "a card";
        var (one, steps) = node.Who == TriggerPlayer.You ? ("you", "your") : ("they", "their");
        return $"{draws}a card except the first one {one} draw in each of {steps} draw steps";
    }
}
