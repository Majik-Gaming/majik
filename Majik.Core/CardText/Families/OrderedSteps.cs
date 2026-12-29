using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The one reader and renderer of a line of two or more instructions, "you draw two cards and lose 2 life", "target player
/// loses 3 life and you gain 3 life" (CR 608.2c): an <see cref="EffectDef.Instructions"/>.
/// Each instruction is read by its own family; this finds where one ends and the next begins, and the words between. A
/// phrase that one family reads whole is never divided, and a phrase that divides two ways is a conflict.
/// </summary>
internal static partial class OrderedSteps
{
    public const string Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350919663";

    private const int MostJoins = 6;
    private const string YouDraw = "you draw ";
    private const string You = "you ";

    // The longer joiner first where one starts another.
    [GeneratedRegex(@"\. Then |\. |, then |, and |, | and |(?<="") (?=[A-Z])")]
    private static partial Regex Joiners();

    [GeneratedRegex(@"\b(?:it|its)\b")]
    private static partial Regex It();

    /// <summary>Whether an instruction may be a step: it reads nothing an earlier step did, and there are games for it.
    /// A new one is not joinable until it is on this list with a game.</summary>
    internal static bool Independent(EffectDef effect) => effect is
        EffectDef.Draw { Count: QuantityDef.Fixed }
        or EffectDef.GainLife { Amount: QuantityDef.Fixed }
        or EffectDef.LoseLife { Amount: QuantityDef.Fixed, Who: not LifeLosers.ThatPlayer }
        or EffectDef.Discard
        or EffectDef.Mill { Count: QuantityDef.Fixed }
        or EffectDef.LibraryLook { Count: QuantityDef.Fixed }
        or EffectDef.PutOwnedCommander { HasteAndReturn: false }
        or EffectDef.UntapChosen
        or EffectDef.DoubleCounters
        or EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed }
        or EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed, Abilities: [] or [QuotedAbilityDef] }
        or EffectDef.MayPutFromHand
            { MaximumCount: null, StampsEntry: false, EntersTappedAndAttacking: false, AdditionalCounters.Count: 0, HasteDuration: null };

    private static string Words(EffectDef.StepJoin join) => join switch
    {
        EffectDef.StepJoin.And => " and ",
        EffectDef.StepJoin.CommaThen => ", then ",
        EffectDef.StepJoin.Sentence => ". ",
        EffectDef.StepJoin.SentenceThen => ". Then ",
        EffectDef.StepJoin.Comma => ", ",
        EffectDef.StepJoin.CommaAnd => ", and ",
        EffectDef.StepJoin.Paragraph => "\n",
        _ => throw new ArgumentOutOfRangeException(nameof(join), join, null),
    };

    private static EffectDef.StepJoin JoinOf(string words) => words == " " ? EffectDef.StepJoin.Sentence
        : Enum.GetValues<EffectDef.StepJoin>().Single(join => Words(join) == words);

    /// <summary>The instructions of <paramref name="phrase"/>, a sentence or sentences without the last period and with a
    /// lower case first letter, their targets declared in <paramref name="grammar"/> in printed order (CR 601.2c); null
    /// when it is not wholly two or more of them. A frame of any kind calls it with its own phrase, whose card and referent
    /// each instruction is read with, and prints the result with <see cref="Render"/>.</summary>
    internal static EffectDef.Instructions? Read(Phrase phrase, IGrammar grammar) => Read(phrase, grammar, Independent);

    /// <summary>As above, for a frame with games for other steps than <see cref="Independent"/>'s: <paramref name="joins"/>
    /// says which.</summary>
    internal static EffectDef.Instructions? Read(Phrase phrase, IGrammar grammar, Func<EffectDef, bool> joins) =>
        Read(phrase, grammar, new GrammarStepReader(joins));

    /// <summary>As above, each step read by <paramref name="reader"/>.</summary>
    internal static EffectDef.Instructions? Read(Phrase phrase, IGrammar grammar, IStepReader reader)
    {
        var (text, card) = (phrase.Text, phrase.Card);
        if (text.Contains('(', StringComparison.Ordinal)) return null;
        IList<Match> cuts = Joiners().Matches(text);
        if (text.Contains('"', StringComparison.Ordinal))
            cuts = cuts.Where(cut => OutsideQuote(text, cut.Index)).ToArray();
        if (cuts.Count is 0 or > MostJoins
            || Grammar.Engine.Start(card).Read<EffectDef>(NodeKind.Effect, phrase) is not null) return null;

        // Piece i..j runs from the cut before it (i - 1) to the cut j: cut cuts.Count is the end of the text.
        string Piece(int i, int j)
        {
            var from = i == 0 ? 0 : cuts[i - 1].Index + cuts[i - 1].Length;
            var piece = text[from..(j == cuts.Count ? text.Length : cuts[j].Index)];
            if (i == 0 || JoinOf(cuts[i - 1].Value) != EffectDef.StepJoin.Sentence) return piece;
            // A new sentence starts with a capital; a piece that does not is no sentence.
            return piece.Length > 0 && char.IsUpper(piece[0]) ? SliceInfo.Lower(piece) : "";
        }

        var found = new List<List<(int From, int To)>>(2);
        var chosen = new List<(int From, int To)>();
        // A piece is probed once, in a session of its own, so a failed division declares no target.
        var probes = new Dictionary<(int, int, bool, Referent), EffectDef?>();
        // CR 608.2c. A later step's "it" is what the steps before it say (Antecedent), not what the event says.
        Phrase WordsOf(int start, int end, Referent it)
        {
            var words = phrase with { Text = Piece(start, end) };
            return it == phrase.Referent || !It().IsMatch(words.Text) ? words
                : words with { Referent = it == Referent.Source ? it : Referent.None };
        }

        void Divide(int start, EffectDef? previous, Referent it)
        {
            for (var end = start; end <= cuts.Count && found.Count < 2; end++)
            {
                var words = WordsOf(start, end, it);
                var afterYou = previous is not null && IsYours(previous);
                var key = (start, end, afterYou, words.Referent);
                if (!probes.TryGetValue(key, out var probe))
                    probes[key] = probe = ReadStep(words, Grammar.Engine.Start(card), afterYou, reader,
                        AllowsConditional(start, end))?.Step;
                if (probe is null || probe is EffectDef.Conditional { Condition: ConditionDef.CountersPutThisWay count }
                    && !count.Follows(previous)) continue;
                chosen.Add((start, end));
                if (end == cuts.Count)
                {
                    if (chosen.Count > 1) found.Add([.. chosen]);
                }
                else Divide(end + 1, probe, Antecedent(probe, it));
                chosen.RemoveAt(chosen.Count - 1);
            }
        }
        Divide(0, null, phrase.Referent);
        if (found.Count > 1) throw new Grammar.ConflictException(text, ["effect.sequence", "effect.sequence"]);
        if (found.Count == 0) return null;

        var steps = new List<EffectDef>();
        var subjects = new List<EffectDef.StepSubject>();
        var between = new List<EffectDef.StepJoin>();
        var lastYours = false;
        var named = phrase.Referent;
        foreach (var (from, to) in found[0])
        {
            // A step that is one only with the first target slot is none after another target.
            if (ReadStep(WordsOf(from, to, named), grammar, lastYours, reader,
                    AllowsConditional(from, to)) is not { } read) return null;
            if (from > 0) between.Add(JoinOf(cuts[from - 1].Value));
            steps.Add(read.Step);
            subjects.Add(read.Subject);
            lastYours = IsYours(read.Step);
            named = Antecedent(read.Step, named);
        }

        return new EffectDef.Instructions(new Seq<EffectDef>(steps))
        {
            Joins = new Seq<EffectDef.StepJoin>(between),
            Subjects = subjects.All(subject => subject == EffectDef.StepSubject.Usual)
                ? default : new Seq<EffectDef.StepSubject>(subjects),
        };

        // A conditional governs the rest of its sentence. Splitting at an inner comma or "and" could
        // otherwise make its last clause unconditional (CR 608.2c).
        bool AllowsConditional(int start, int end) => start > 0
            && text[cuts[start - 1].Index] == '.'
            && (end == cuts.Count || text[cuts[end].Index] == '.');
    }

    private static bool OutsideQuote(string text, int index)
    {
        var outside = true;
        for (var i = 0; i < index; i++)
            if (text[i] == '"') outside = !outside;
        return outside;
    }

    /// <summary>What "it" means after <paramref name="step"/> (CR 608.2c): the one object the step changed, or what it meant
    /// before a step that names no object. A target, a group, a card in a hand or library, or a new token gives no safe reading.</summary>
    internal static Referent Antecedent(EffectDef step, Referent before) => step is EffectDef.Draw or EffectDef.PlayersDraw
        or EffectDef.GainLife or EffectDef.LoseLife or EffectDef.LibraryLook ? before : step.NextReferent;

    // "You" does it: a following bare verb has the same subject.
    private static bool IsYours(EffectDef step) =>
        step is EffectDef.Draw or EffectDef.GainLife or EffectDef.LoseLife { Who: LifeLosers.You }
            or EffectDef.Discard or EffectDef.Mill { Who: Drawers.You } or EffectDef.LibraryLook
            or EffectDef.CreatePredefinedTokens or EffectDef.CreateCreatureTokens;

    private static (EffectDef Step, EffectDef.StepSubject Subject)? ReadStep(
        Phrase phrase, IGrammar grammar, bool afterYou, IStepReader reader, bool allowsConditional)
    {
        var piece = phrase.Text;
        if (allowsConditional && piece.StartsWith("if ", StringComparison.Ordinal)
            && ConditionalStep.Read(phrase, grammar, reader) is { } conditional)
            return (conditional, EffectDef.StepSubject.Usual);
        var subject = EffectDef.StepSubject.Usual;
        if (piece.StartsWith(YouDraw, StringComparison.Ordinal))
            (piece, subject) = (piece[You.Length..], EffectDef.StepSubject.Named);
        else if (piece.StartsWith("lose ", StringComparison.Ordinal) || piece.StartsWith("gain ", StringComparison.Ordinal))
        {
            if (!afterYou) return null;
            (piece, subject) = (You + piece, EffectDef.StepSubject.Shared);
        }

        if (reader.Read(phrase with { Text = piece, AsStep = true }, grammar) is not { } step
            || !reader.Joins(step, grammar.Targets)) return null;
        return (step, subject);
    }

    /// <summary>The words of <paramref name="node"/> as <see cref="Read"/> takes them.</summary>
    internal static string Render(EffectDef.Instructions node, IRenderer renderer) =>
        Render(node, renderer, new GrammarStepReader(Independent))
            ?? throw new InvalidOperationException("A step has no words.");

    /// <summary>As above, each step printed by <paramref name="reader"/>; null when one of them has no words.</summary>
    internal static string? Render(EffectDef.Instructions node, IRenderer renderer, IStepReader reader)
    {
        var text = new System.Text.StringBuilder();
        for (var i = 0; i < node.Steps.Count; i++)
        {
            var printed = node.Steps[i] is EffectDef.Conditional conditional
                ? ConditionalStep.Render(conditional, renderer, reader) : reader.Render(node.Steps[i], renderer);
            if (printed is not { } words) return null;
            var subject = node.Subjects.Count == 0 ? EffectDef.StepSubject.Usual : node.Subjects[i];
            words = subject switch
            {
                EffectDef.StepSubject.Named => You + words,
                EffectDef.StepSubject.Shared when words.StartsWith(You, StringComparison.Ordinal) => words[You.Length..],
                EffectDef.StepSubject.Shared => throw new InvalidOperationException("This instruction carries no subject."),
                _ => words,
            };
            if (i > 0)
            {
                var join = Words(node.Joins[i - 1]);
                text.Append(text.Length > 0 && text[^1] == '"' && join.StartsWith('.') ? join[1..] : join);
            }
            text.Append(i > 0 && node.Joins[i - 1] == EffectDef.StepJoin.Sentence ? SliceInfo.Sentence(words) : words);
        }

        return text.ToString();
    }
}
