using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>A family whose lines read the cards another line of the same face exiled ("the exiled card", "cards exiled with
/// it"): the two are linked abilities (CR 607.2a). The generator marks the exiling line to record what it takes, and
/// refuses the card when no line records it (<see cref="ExileLinkage"/>).</summary>
internal interface IReadsExiled;

/// <summary>
/// CR 607.2a — the link between the lines of one face. A card with a line a <see cref="IReadsExiled"/> family reads has
/// its triggered "exile ..." record what it takes (<see cref="EffectDef.Exile.ForLinked"/>); a card with no such line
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
                if (family is IReadsExiled && family.Read(card, line) is not null) return true;
        }
        return false;
    }

    /// <summary>The abilities with every exile they make recorded.</summary>
    internal static Seq<AbilityDef> Link(Seq<AbilityDef> abilities) =>
        new(abilities.Select(ability => ability is TriggeredAbilityDef trigger ? Mark(trigger, linked: true) : ability));

    /// <summary>The frame as its line alone reads it: a family that writes a definition asks whether the line reads back to
    /// the frame, and the link is the face's, not the line's.</summary>
    internal static TriggeredAbilityDef Unlinked(TriggeredAbilityDef frame) => (TriggeredAbilityDef)Mark(frame, linked: false);

    /// <summary>Whether one of <paramref name="abilities"/> records what it exiles.</summary>
    internal static bool Records(IEnumerable<AbilityDef> abilities) => abilities.Any(ability =>
        ability is AbilityDef.Keyword { Name: Hideaway.Keyword } || ability is TriggeredAbilityDef { Effect.RecordsExile: true });

    private static AbilityDef Mark(TriggeredAbilityDef trigger, bool linked) =>
        trigger.Effect.WithExileRecorded(linked) is { } effect ? trigger with { Effect = effect } : trigger;
}
