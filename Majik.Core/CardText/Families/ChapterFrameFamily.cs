using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The chapter frame, "[numbers] — [effect]." on a Saga (CR 715.2, 715.2c). A chapter may carry a name before a second
/// dash, which is flavour and no part of the ability (CR 207.2). The effect is any the grammar reads, tried as printed and
/// with a small first letter, and the targets are those it names. A modal chapter is not read. The build
/// (<see cref="PrintedSagaFaces"/>) and the proof (<see cref="ChapterLineFamily"/>) both read a line through this frame, so
/// they cannot read it differently. This frame claims no line.
/// </summary>
public sealed partial class ChapterFrameFamily : INodeFamily<ChapterDef>
{
    [GeneratedRegex(@"\A(?<numbers>[IVX]+(?:, [IVX]+)*) — (?<body>[^\n•]+)\.\z", RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    // The name of a chapter: words with no sentence end, quotation or cost, then a dash.
    [GeneratedRegex(@"\A[^.{}:""“—]+ — ", RegexOptions.CultureInvariant)]
    private static partial Regex ChapterName();

    public string Id => "frame.chapter";

    public NodeKind Kind => NodeKind.Ability;

    public Type NodeType => typeof(ChapterDef);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 207.2", "CR 715.2", "CR 715.2c"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348736817",
        // The enclosing whole-line family's games prove the frame with its effect.
        Form = ProofForm.PerCardGames,
    };

    public ChapterDef? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m
            || phrase.Card is null || !phrase.Card.TypeLine.Contains(nameof(CardSubtype.Saga), StringComparison.Ordinal))
            return null;
        var body = ChapterName().Replace(m.Groups["body"].Value, "");
        var words = SelfReference.Normalise(body, phrase.Card);
        var effect = ReadEffect(phrase with { Text = words }, grammar)
            ?? ReadEffect(phrase with { Text = SliceInfo.Lower(words) }, grammar);
        if (effect is null) return null;
        return new ChapterDef(ChapterDef.NumbersOf(m.Groups["numbers"].Value), effect, new Seq<TargetSpec>(grammar.Targets))
        {
            PrintedReference = ReferenceIn(words, body),
        };
    }

    // The delayed-return instruction uses the same phrase as a spell or another triggered ability (CR 603.7).
    internal static EffectDef? ReadEffect(Phrase phrase, IGrammar grammar) =>
        grammar.Read<EffectDef>(NodeKind.Effect, phrase)
        ?? (ExileReturnPhrase.Read(phrase, grammar) is { } returns && grammar.Targets is [var target]
            && IsProvedReturn(returns, target) ? returns : null);

    internal static bool IsProvedReturn(EffectDef.ExileThenReturn effect, TargetSpec target) =>
        target is { Min: 0, Max: 1, MaximumQuantity: null, Rules.NotItsSource: true }
        && TargetPhraseFamily.Print(target) == "up to one other target permanent you control"
        && effect is
        {
            Who: Affected.Target { Slot: 0, JoinedSource: null },
            When: ReturnTime.NextEndStep, Under: ReturnedUnder.Owner, Noun: ReturnNoun.ThatCard,
            Tapped: false, With: null, TimeFirst: false, OwnersPlural: false,
        };

    internal static string RenderEffect(EffectDef effect, IRenderer renderer) => effect is EffectDef.ExileThenReturn returns
        ? ExileReturnPhrase.Write(returns, renderer)
            ?? throw new InvalidOperationException("The chapter's exile and return has no printed form.")
        : renderer.Render(NodeKind.Effect, effect);

    /// <summary>What <paramref name="printed"/> has where <paramref name="normalised"/> has the self-reference mark, or
    /// null when it has no one mark.</summary>
    internal static string? ReferenceIn(string normalised, string printed)
    {
        var at = normalised.IndexOf(SelfReference.Mark, StringComparison.Ordinal);
        if (at < 0) return null;
        var tail = normalised.Length - at - SelfReference.Mark.Length;
        return printed.Length > at + tail && printed.StartsWith(normalised[..at], StringComparison.Ordinal)
            && printed.EndsWith(normalised[^tail..], StringComparison.Ordinal) ? printed[at..^tail] : null;
    }

    /// <summary>The line written from the record's numbers and effect. A chapter's name is not in the record, so a named
    /// chapter does not print back and no line family claims it.</summary>
    public string Render(ChapterDef node, IRenderer renderer)
    {
        if (node.Effect is not { } effect) return node.Text!;
        renderer.UseTargets([.. node.Targets]);
        return $"{ChapterDef.LabelOf(node.Chapters)} — {SliceInfo.Sentence(RenderEffect(effect, renderer))}.";
    }
}
