using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A whole chapter line (<see cref="ChapterFrameFamily"/>) of a one-face Saga that is no creature, whose effect has a game
/// in a chapter: one or two fixed creature tokens, plain or flying (CR 111.2), or damage from the Saga to each creature
/// and each opponent (CR 120.1), or the life-loss rider of a graveyard exile (CR 119.3, 701.13a),
/// or the removal of one required target, or of "up to one other target artifact or enchantment" (CR 115.1d, 603.3d), or
/// the exile of "up to one other target permanent you control" until the next end step (CR 603.7). An optional chapter
/// without a target still goes on the stack, and the Saga itself is never the "other" target.
/// Another effect joins <see cref="IsProved"/> only with such a game. A card the
/// hand-written chapter bodies drive is not read (<see cref="SagaBinder.LegacyBodyNames"/>): its chapters are not what
/// this reading says. The parameters are the chapter numbers joined by "+" and the effect, with "; " for each ", "
/// (a citation parameter holds no comma), such as "I+II;create a 1/1 white Soldier creature token". The words the line
/// calls its Saga by ("This Saga") are the reading's <see cref="LineReading.Self"/>.
/// </summary>
public sealed class ChapterLineFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "chapter";

    public ChapterLineFamily() : base(FamilyName, "CR 111.2", "CR 111.3", "CR 603.3d", "CR 608.2b",
        "CR 707.2", "CR 715.2", "CR 715.2c",
        "CR 715.3", "CR 715.4") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348736817",
        Form = ProofForm.Scenarios,
    };

    protected override bool ReadsChapters => true;

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || !IsEnchantmentSaga(card)
            || SagaBinder.LegacyBodyNames.Contains(card.Name)) return null;
        if (Grammar.Engine.ReadAbilitySyntax<ChapterDef>(printed.RecordText, card, out _) is not { } frame
            || !IsProved(frame)) return null;
        var rendered = Render(frame);
        return rendered == Normalised(printed.RecordText, card) && TrySelf(rendered, printed.RecordText, out var self)
            ? new LineReading(Name, Parameters(frame), self) : null;
    }

    // The mark stands for exactly what the line prints there; a line with no mark is printed as rendered.
    private static bool TrySelf(string rendered, string printed, out string? self)
    {
        self = ChapterFrameFamily.ReferenceIn(rendered, printed);
        return rendered.Contains(SelfReference.Mark, StringComparison.Ordinal) ? self is not null : rendered == printed;
    }

    // A Saga of its one face that is not a creature (the creature Sagas come later).
    internal static bool IsEnchantmentSaga(CardEntity card) =>
        card.Layout == "saga" && card.Faces.Count == 0 && LineText.HasOneFace(card)
        && LineText.IsA(card, CardType.Enchantment.ToString()) && !LineText.IsA(card, CardType.Creature.ToString());

    /// <summary>The effect nodes this family claims. A node joins only with a real game of it in a chapter.</summary>
    private static bool IsProved(ChapterDef frame) => frame.Targets switch
    {
        [] => frame.Effect?.HasChapterGame == true && frame.Effect is not EffectDef.ExileFromGraveyards,
        [var target] when target == TargetSpec.Player() =>
            frame.Effect is EffectDef.ExileFromGraveyards { What: GraveyardCards.TargetPlayers { Slot: 0 }, HasChapterGame: true },
        [var target] when IsProvedRemovalTarget(target) => frame.Effect is
            EffectDef.Destroy { Who: Affected.Target { Slot: 0, JoinedSource: null }, CantBeRegenerated: false }
            or EffectDef.Exile { Who: Affected.Target { Slot: 0, JoinedSource: null }, ForLinked: false },
        [var target] when frame.Effect is EffectDef.ExileThenReturn returns =>
            ChapterFrameFamily.IsProvedReturn(returns, target),
        [_] when frame.Effect is EffectDef.PutCounters put =>
            CountedTargetCountersRow.FixedBound(put, frame.Targets),
        [{ Min: 0, Max: 1, MaximumQuantity: null, Rules.NotItsSource: true } target]
            when TargetPhraseFamily.Print(target) == "up to one other target artifact or enchantment" =>
            frame.Effect is EffectDef.Destroy { Who: Affected.Target { Slot: 0, JoinedSource: null }, CantBeRegenerated: false },
        _ => false,
    };

    // CR 603.3d, 608.2b: these removal instructions have chapter games with one required battlefield target.
    private static bool IsProvedRemovalTarget(TargetSpec target) =>
        target is { Filter: ZoneSelector { Zone: ZoneType.Battlefield }, Min: 1, Max: 1, MaximumQuantity: null }
        && TargetPhraseFamily.Print(target) is "target creature" or "target land" or "target nonland permanent"
            or "target artifact an opponent controls" or "target nonland permanent an opponent controls";

    private static string Render(ChapterDef frame) => Grammar.Engine.Start().Render(NodeKind.Ability, frame);

    private static string Parameters(ChapterDef frame)
    {
        var renderer = Grammar.Engine.Start();
        renderer.UseTargets([.. frame.Targets]);
        return $"{ChapterDef.LabelOf(frame.Chapters).Replace(", ", "+", StringComparison.Ordinal)};"
            + ChapterFrameFamily.RenderEffect(frame.Effect!, renderer).Replace(", ", "; ", StringComparison.Ordinal);
    }

    // The frame a citation's parameters stand for: only the canonical spelling, the one the reader writes.
    private ChapterDef? NodeOf(LineReading reading)
    {
        if (reading.Family != Name || reading.Rest is not null) return null;
        var parts = reading.Parameters.Split(';', 2);
        var grammar = Grammar.Engine.Start();
        if (parts.Length != 2 || ChapterDef.TryNumbersOf(parts[0].Replace("+", ", ", StringComparison.Ordinal)) is not { } chapters
            || ChapterFrameFamily.ReadEffect(
                new Phrase(parts[1].Replace("; ", ", ", StringComparison.Ordinal), null), grammar) is not { } effect) return null;
        var frame = new ChapterDef(chapters, effect, new Seq<TargetSpec>(grammar.Targets)) { PrintedReference = reading.Self };
        if (!IsProved(frame) || Parameters(frame) != reading.Parameters) return null;
        // The line has the self-reference exactly when the reading says what it prints as.
        return Render(frame).Contains(SelfReference.Mark, StringComparison.Ordinal) == (reading.Self is not null) ? frame : null;
    }

    // The printed line of a read chapter, with the words it calls its Saga by.
    private static string Print(ChapterDef frame) => Render(frame) is var line && frame.PrintedReference is { } self
        ? line.Replace(SelfReference.Mark, self, StringComparison.Ordinal) : line;

    protected override string? PrintLine(LineReading reading) => NodeOf(reading) is { } frame ? Print(frame) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        NodeOf(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    // A citation leaves the Saga's words out: without a card, its line is "This Saga".
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        if (base.UnciteCore(citation, card) is { } plain) return plain;
        var head = $"{CardRecords.FamilyProofPrefix}{Name}(";
        if (!citation.StartsWith(head, StringComparison.Ordinal) || !citation.EndsWith(')')) return null;
        var reading = new LineReading(Name, citation[head.Length..^1], "This Saga");
        return PrintLine(reading) is null ? null : reading;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not ChapterDef frame || !IsProved(frame)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (frame.Effect!.SourceIn(writer) is not { } effect) return null;
        var targets = frame.Targets.Select((spec, slot) => TargetSpecSource.TryWrite(spec, writer, frame.Effect, slot)).ToArray();
        if (targets.Contains(null)) return null;
        var targetSource = targets.Length == 0 ? "" : $", Seq.Of({string.Join(", ", targets)})";
        var namespaces = writer.Namespaces.Append("Majik.Core.Definitions");
        if (targets.Length != 0) namespaces = namespaces.Append("Majik.Core.Targeting");
        if (targets.Any(target => target!.StartsWith("TargetPhraseFamily.", StringComparison.Ordinal)))
            namespaces = namespaces.Append("Majik.Core.CardText.Families");
        return AbilitySourceCall.Needing(
            $"WithAbility(new ChapterDef(Seq.Of({string.Join(", ", frame.Chapters.Select(n => DefinitionLiterals.Number(n)))}), {effect}{targetSource})"
                + (frame.PrintedReference is { } self ? $" {{ PrintedReference = {writer.Self(self)} }}" : "") + ")",
            [.. namespaces.Distinct()]);
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ChapterDef frame && IsProved(frame) ? Print(frame) : null;
}
