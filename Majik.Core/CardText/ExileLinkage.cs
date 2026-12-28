using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>A family whose lines read the cards another line of the same face exiled ("the exiled card", "cards exiled with
/// it"): the two are linked abilities (CR 607.2a). The generator marks the exiling line to record what it takes, and
/// refuses the card when no line records it (<see cref="ExileLinkage"/>).</summary>
internal interface IReadsExiled
{
    bool ReadsExiled(LineReading reading) => true;
}

/// <summary>
/// CR 607.2a — the link between the lines of one face. A card with a line a <see cref="IReadsExiled"/> family reads has
/// its triggered and activated writers record what they take (<see cref="EffectDef.Exile.ForLinked"/>); a card with no such line
/// records nothing. Hideaway records its own card (CR 702.75a).
/// </summary>
internal static class ExileLinkage
{
    /// <summary>Whether a line of <paramref name="card"/> reads what another of them exiled.</summary>
    internal static bool IsRead(CardEntity card)
    {
        // Every such line says "exiled"; most cards say it nowhere, and asking them costs nothing. Only a one-faced card's
        // lines are read, so its own text is all there is.
        if (card.OracleText?.Contains("exiled", StringComparison.OrdinalIgnoreCase) != true) return false;
        foreach (var line in PrintedLines.Of(card))
        {
            if (line.Number == 0) continue;
            foreach (var family in DefinitionGenerator.Readers)
                if (family is IReadsExiled linked && family.Read(card, line) is { } reading && linked.ReadsExiled(reading)) return true;
        }
        return false;
    }

    /// <summary>The abilities with every supported exile recorded.</summary>
    internal static Seq<AbilityDef> Link(Seq<AbilityDef> abilities) => new(abilities.Select(static ability => ability switch
    {
        TriggeredAbilityDef trigger when trigger.Effect.WithExileRecorded(true) is { } effect => trigger with { Effect = effect },
        ActivatedAbilityDef activation when activation.Effect.WithExileRecorded(true) is { } effect => activation with { Effect = effect },
        _ => ability,
    }));

    /// <summary>The frame as its line alone reads it: the link is the face's, not the line's.</summary>
    internal static TriggeredAbilityDef Unlinked(TriggeredAbilityDef frame) =>
        frame.Effect.WithExileRecorded(false) is { } effect ? frame with { Effect = effect } : frame;

    internal static string? Problem(CardEntity card, IReadOnlyList<GeneratedLine> lines)
    {
        if (!lines.SelectMany(line => line.Abilities).Any(ability => RecordedExiles(ability) > 0))
            return "a line reads the exiled card, and no line of it records one";

        // CR 607.2a–b: a reading line means every card its face exiles. A printed exile that no effect records is refused:
        // another sentence of a recording line, a cost, a replacement. The words only refuse; they say nothing about effects.
        foreach (var printed in PrintedLines.Of(card))
        {
            if (printed.Number == 0 || lines.FirstOrDefault(line => line.Line == printed.Number) is not { } line) continue;
            if (PrintedExiles(LineText.Bare(printed.Text)) > line.Abilities.Sum(RecordedExiles))
                return $"line {printed.Number} can exile cards without recording them for its linked ability";
        }
        return null;
    }

    private static int PrintedExiles(string text) =>
        text.Split(NotLetters, StringSplitOptions.RemoveEmptyEntries).Count(static word =>
            word.Equals("exile", StringComparison.OrdinalIgnoreCase) || word.Equals("exiles", StringComparison.OrdinalIgnoreCase));

    private static readonly char[] NotLetters = [' ', ',', '.', ':', ';', '"', '\n', '—'];

    private static int RecordedExiles(AbilityDef ability) => ability switch
    {
        AbilityDef.Keyword { Name: Hideaway.Keyword } => 1,
        TriggeredAbilityDef trigger => RecordedExiles(trigger.Effect),
        ActivatedAbilityDef activation => RecordedExiles(activation.Effect),
        _ => 0,
    };

    private static int RecordedExiles(EffectDef effect) =>
        effect is EffectDef.Sequence sequence ? sequence.Steps.Sum(RecordedExiles) : effect.RecordsExile ? 1 : 0;
}
