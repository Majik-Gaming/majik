using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A mill followed by an independent choice from the whole graveyard, including older cards (CR 404.2, 608.2c).</summary>
internal sealed class MillThenReturnRow : TriggerInstructionRow
{
    private const string From = " from your graveyard to your hand";
    private const string Comma = ", then ";
    private const string Period = ". Then ";
    private const string May = "you may return ";
    private const string You = "you return ";
    private const string Return = "return ";
    private const string UpTo = "up to ";
    private const string And = " and ";

    internal override string Id => "mill-then-return";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.Instructions),
        InstructionHost.Trigger | InstructionHost.Spell, ["mill ", "each player mills "], RequiredText: From);

    internal override bool Records(EffectDef effect) => effect is EffectDef.Instructions
        { Steps: [EffectDef.Mill, EffectDef.ReturnFromGraveyard { HandChoice: not null }] };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Instructions
        {
            Joins: [EffectDef.StepJoin.CommaThen or EffectDef.StepJoin.SentenceThen],
            Subjects.Count: 0,
            Steps: [EffectDef.Mill { Who: Drawers.You or Drawers.Each { Group: DamagedPlayers.Each },
                Count: QuantityDef.Fixed { Value: > 0 }, ExplicitYou: false },
                EffectDef.ReturnFromGraveyard { Who: Affected.YourGraveyardCards { ExceptSacrificed: false,
                    NamesDestinationInArrival: false }, To: ReturnTo.Hand, HandChoice: { } hand, IfUnable: var fallback,
                    MayReturn: false, OpponentChoosesOne: false } back],
        } && ((Affected.YourGraveyardCards)back.Who).Filter == ObjectFilter.Any
            // The creature/Spacecraft return belongs with whole-card Station proof.
            && hand.Kind is not CostSpellFilter.Either
            { Left: CostSpellFilter.Type { Value: CardType.Creature }, Right: CostSpellFilter.Subtype { Value: CardSubtype.Spacecraft } }
            && (fallback is null || !hand.Optional && hand.UpTo == 0 && hand.SecondKind is null
                && HandSelectionWords.SupportsTail(fallback, EffectDef.HandSelectionCondition.IfImpossible));

    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var line = phrase.Text.AsSpan();
        if (!line.StartsWith("mill ", StringComparison.OrdinalIgnoreCase)
            && !line.StartsWith("each player mills ", StringComparison.OrdinalIgnoreCase)) return null;
        var destination = line.IndexOf(From, StringComparison.Ordinal);
        if (destination < 0) return null;
        var at = line[..destination].IndexOf(Comma, StringComparison.Ordinal);
        var join = at >= 0 ? Comma : Period;
        if (at < 0) at = line[..destination].IndexOf(Period, StringComparison.Ordinal);
        if (at < 0 || MillEffectFamily.ReadNamed(SliceInfo.Lower(phrase.Text[..at]), session)
            is not { Who: Drawers.You or Drawers.Each { Group: DamagedPlayers.Each } } mill)
            return null;

        var words = SliceInfo.Lower(phrase.Text[(at + join.Length)..destination]);
        if (ReadChoice(words) is not { } hand
            || !HandSelectionWords.ReadTail(phrase.Text[(destination + From.Length)..], phrase, session, out var next, out var condition)
            || next is not null && condition != EffectDef.HandSelectionCondition.IfImpossible)
            return null;

        var back = new EffectDef.ReturnFromGraveyard(new Affected.YourGraveyardCards(ObjectFilter.Any), new ReturnTo.Hand())
        {
            HandChoice = hand,
            IfUnable = next,
        };
        var steps = new EffectDef.Instructions(Seq.Of<EffectDef>(mill, back))
        {
            Joins = Seq.Of(join == Comma ? EffectDef.StepJoin.CommaThen : EffectDef.StepJoin.SentenceThen),
        };
        return Matches(steps) ? steps : null;
    }

    private static EffectDef.GraveyardHandChoice? ReadChoice(string words)
    {
        if (words.StartsWith(You + UpTo, StringComparison.Ordinal) && words.EndsWith(" cards", StringComparison.Ordinal))
        {
            var start = You.Length + UpTo.Length;
            var end = words.IndexOf(' ', start);
            if (end < start || end + 1 >= words.Length - " cards".Length) return null;
            var count = LineText.NumberOf(words[start..end]);
            return count is >= 2 and <= 5 && LineText.NumberWord(count) == words[start..end]
                && CostModifierFamily.ReadCardWords(words[(end + 1)..^" cards".Length]) is { } kind
                ? new(kind) { UpTo = count } : null;
        }

        var optional = words.StartsWith(May, StringComparison.Ordinal);
        if (!optional && !words.StartsWith(Return, StringComparison.Ordinal)) return null;
        var noun = words[(optional ? May.Length : Return.Length)..];
        var and = noun.IndexOf(And, StringComparison.Ordinal);
        if (and >= 0 && !optional)
            return HandSelectionWords.ReadNoun(noun[..and]) is { Style: CardNounStyle.Shared } first
                && HandSelectionWords.ReadNoun(noun[(and + And.Length)..]) is { Style: CardNounStyle.Shared } second
                ? new(first.Kind) { SecondKind = second.Kind } : null;

        return HandSelectionWords.ReadNoun(noun) is { } one ? new(one.Kind) { Optional = optional, NounStyle = one.Style } : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (effect is not EffectDef.Instructions
            { Steps: [EffectDef.Mill mill, EffectDef.ReturnFromGraveyard { HandChoice: { } hand, IfUnable: var fallback }] } steps
            || !Matches(steps) || MillEffectFamily.RenderWords(mill, renderer) is not { } millWords) return null;

        var returnWords = hand.UpTo > 0
            ? $"{You}{UpTo}{LineText.NumberWord(hand.UpTo)} {CardKindPhrase.PrintBare(hand.Kind)} cards"
            : (hand.Optional ? May : Return) + HandSelectionWords.PrintNoun(hand.Kind, hand.NounStyle)
                + (hand.SecondKind is { } second ? And + HandSelectionWords.PrintNoun(second, CardNounStyle.Shared) : "");
        return millWords + (steps.Joins[0] == EffectDef.StepJoin.CommaThen ? Comma : Period) + returnWords
            + From + HandSelectionWords.PrintTail(fallback, EffectDef.HandSelectionCondition.IfImpossible, renderer);
    }
}
