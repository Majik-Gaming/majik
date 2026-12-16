using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A family's proof plays every card that prints the family's line, and a
/// card's other lines may ask its controller something on the way (a target
/// for what it does as it enters, or as it is tapped for mana). The answers
/// here let the game go on; what those other lines do is their own proof's.
/// </summary>
internal static class OtherLines
{
    private static readonly PumpUntilEndOfTurnFamily EntryPump = new();
    private static readonly PutCountersOnTargetFamily EntryCounters = new();

    /// <summary>
    /// Games about another line can decline unscripted optional actions of a permanent's own entry triggers.
    /// Match the actual firing so an ability that also fires in combat still needs its combat answer.
    /// </summary>
    public static void DeclineUnscriptedEntryChoices(TestGame game)
    {
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        foreach (var player in game.Players)
            game.Script(player).OtherOptionalAnswer = () =>
                game.Services.Stack.CurrentlyResolving is ITriggeredAbility resolving
                && firings.LastOrDefault(firing => ReferenceEquals(firing.Ability, resolving))?.TriggeringEvent
                    is CardMovedEvent { ToZone: ZoneType.Battlefield } entry
                && ReferenceEquals(resolving.Source, entry.Card) ? false : null;
    }

    public static void Answer(TestGame game, CardEntity row) => Answer(game, row, game.Alice, game.Bob);

    /// <summary>Queues <paramref name="you"/>'s answers for the prompts of <paramref name="row"/>'s
    /// other lines: the opponent for a line that targets a player, and a
    /// creature card in your graveyard for one that targets such a card, and
    /// a creature outside the test's combat for a targeted entry pump or a counter put on a target creature.</summary>
    public static void Answer(TestGame game, CardEntity row, Player you, Player opponent)
    {
        var text = row.OracleText ?? "";
        if (text.Contains("target opponent", StringComparison.Ordinal) || text.Contains("target player", StringComparison.Ordinal))
        {
            for (var i = 0; i < 3; i++) game.Script(you).QueueTargets([opponent]);
        }
        else if (text.Contains("card from your graveyard", StringComparison.Ordinal))
        {
            var bears = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
            game.Script(you).QueueYesNo(true);
            game.Script(you).QueueTargets([bears]);
        }

        if (PumpUntilEndOfTurnFamily.MayRead(text))
            foreach (var line in PrintedLines.Of(row).Where(line => EntryPump.Read(row, line.RecordText) is not null))
            {
                var bystander = game.Place(opponent, "Grizzly Bears");
                game.Script(you).QueueTargets([bystander]);
            }

        if (!PutCountersOnTargetFamily.MayRead(text)) return;
        foreach (var reading in PrintedLines.Of(row).Select(line => EntryCounters.Read(row, line.RecordText)).OfType<LineReading>())
        {
            if (PutCountersOnTargetProof.Partition(reading) == PutCountersOnTargetFamily.Enters)
                game.Script(you).QueueTargets([game.Place(opponent, "Grizzly Bears")]);
            else
            {
                var frame = PutCountersOnTargetFamily.Frame(reading)!;
                game.Script(you).QueueTargets(PutCountersOnTargetProof.ArrangeTargets(game, you, frame.Targets[0]));
            }
        }
    }
}
