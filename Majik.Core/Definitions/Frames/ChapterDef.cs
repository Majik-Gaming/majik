using Majik.Core.Abilities;
using Majik.Core.CardData.Sagas;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Players.Agents;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 715.2. One printed chapter line of a Saga: the chapter numbers it names ("I, II —" is a chapter ability
/// for each, CR 715.2c) and the effect and targets read from it. A read line keeps no printed text: the effect says
/// it, with <see cref="PrintedReference"/> for the words it calls its Saga by. A line whose effect is not read keeps
/// its text instead: each of its chapters is on the card as an unread chapter, which refuses the card.
/// A face's final chapter number is the greatest its lines name (<see cref="FaceDef.FinalChapter"/>).
/// </summary>
public sealed record ChapterDef : FrameDef
{
    /// <summary>A line whose effect is not read, as printed.</summary>
    public ChapterDef(Seq<int> chapters, string text)
        : this(chapters, text, effect: null, targets: default) => ArgumentException.ThrowIfNullOrWhiteSpace(text);

    /// <summary>A line whose effect is read.</summary>
    public ChapterDef(Seq<int> chapters, EffectDef effect, Seq<TargetSpec> targets = default)
        : this(chapters, text: null, effect, targets) => ArgumentNullException.ThrowIfNull(effect);

    private ChapterDef(Seq<int> chapters, string? text, EffectDef? effect, Seq<TargetSpec> targets)
    {
        if (chapters.Count == 0 || chapters.Any(number => number < 1))
            throw new ArgumentException("A chapter line names at least one chapter, counted from I.", nameof(chapters));
        DefinitionTargets.RefuseRuntimeBound(targets, effect);
        Chapters = chapters;
        Text = text;
        Effect = effect;
        Targets = targets;
    }

    [DefinitionConstructor]
    private static ChapterDef FromDefinition(Seq<int> chapters, string? text = null, EffectDef? effect = null,
        Seq<TargetSpec> targets = default) =>
        text is null ? new(chapters, effect!, targets)
            : effect is null && targets.Count == 0 ? new(chapters, text)
            : throw new ArgumentException("A chapter carries printed text or a read effect and its targets.", nameof(text));

    public Seq<int> Chapters { get; }

    /// <summary>The line as printed, for a line whose effect is not read; else null.</summary>
    public string? Text { get; }

    /// <summary>The words the line calls its Saga by ("This Saga", CR 201.5), when it names it.</summary>
    public string? PrintedReference { get; init; }

    public EffectDef? Effect { get; }

    public Seq<TargetSpec> Targets { get; }

    internal override IEnumerable<LinkDef> Reads => Effect?.Links ?? [];

    internal override void Materialize(FrameBuildContext context)
    {
        foreach (var number in Chapters)
        {
            // A card that is not built as a permanent (a sorcery with a Saga back) cannot run a chapter.
            if (Effect is null || context.Card is not Permanent saga)
            {
                context.Add(new UnreadSagaChapter(number, Text ?? $"{LabelOf(Chapters)} — (this card cannot run it)"));
                continue;
            }
            context.Add(Build(saga, context.Owner, number, restored: null));
        }
    }

    /// <summary>The ability of one chapter of this line, for <paramref name="saga"/>. With <paramref name="restored"/>,
    /// it is the firing a copy of the game carries, with the identity that firing had (CR 715.2, 603.3).</summary>
    internal TriggeredAbility Build(Permanent saga, Player owner, int number, TriggerIdentity? restored)
    {
        var effect = Effect ?? throw new InvalidOperationException("An unread chapter has no ability to build.");
        return (TriggeredAbility)SagaState.Chapter(saga, owner, number,
            (_, resolution) => effect.Resolve(new EffectContext(resolution, saga)),
            Targets.Select(spec => TargetRequest.For(spec, effect)), restored, TriggerProgram.OfChapter(this, number));
    }

    /// <summary>The numbers a chapter symbol list names, "I, II" (CR 715.2a).</summary>
    internal static Seq<int> NumbersOf(string label) => TryNumbersOf(label)
        ?? throw new InvalidOperationException($"Unsupported Saga chapter numbers {label}.");

    /// <summary><see cref="NumbersOf"/>, or null for a list with a symbol no chapter has.</summary>
    internal static Seq<int>? TryNumbersOf(string label)
    {
        var numbers = label.Split(", ").Select(symbol => Array.IndexOf(Symbols, symbol) + 1).ToArray();
        return numbers.Contains(0) ? null : new Seq<int>(numbers);
    }

    /// <summary>The symbol list of chapter numbers, "I, II".</summary>
    internal static string LabelOf(Seq<int> chapters) => string.Join(", ", chapters.Select(number => Symbols[number - 1]));

    private static readonly string[] Symbols = ["I", "II", "III", "IV", "V", "VI"];
}

/// <summary>CR 702.155. The face's printed read ahead.</summary>
internal sealed record ReadAheadDef : FrameDef
{
    internal override void Materialize(FrameBuildContext context) => context.Add(new ReadAhead());
}
