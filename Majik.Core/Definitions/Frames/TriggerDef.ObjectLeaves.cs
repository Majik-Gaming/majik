using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>The departure an <see cref="TriggerDef.ObjectLeaves"/> watches.</summary>
public enum DepartureEvent
{
    /// <summary>"Dies": put into a graveyard from the battlefield (CR 700.4).</summary>
    Dies,

    /// <summary>"Is put into a graveyard from the battlefield" (CR 603.6c).</summary>
    PutIntoGraveyard,

    /// <summary>"Leaves the battlefield": to any zone (CR 603.6c).</summary>
    Leaves,

    /// <summary>"Is returned to hand": moves from the battlefield to a hand (CR 400.3, 603.10a).</summary>
    ReturnsToHand,
}

public abstract partial record TriggerDef
{
    /// <summary>
    /// "Whenever [this creature or] [a|an|another] [permanent] [you control] dies", "... is put into a graveyard from the
    /// battlefield", "... leaves the battlefield", "Whenever one or more [permanents] die" and "When enchanted creature dies"
    /// (CR 603.6c, 603.10a, 700.4). It looks back:
    /// <see cref="What"/> is asked of the permanent while it is still on the battlefield, with every permanent leaving at the
    /// same time, so its types, power, counters and controller are those it had as it left, and a source leaving in the same
    /// move sees the others. There is no one "it" to act on: the card in the graveyard is another object (CR 400.7).
    /// </summary>
    /// <param name="Whose">Whose permanent it was as it left: "you control", "an opponent controls", or any.</param>
    /// <param name="What">The permanent: the noun and its limits.</param>
    /// <param name="To">The departure.</param>
    /// <param name="Another">"Another": not the source itself (CR 603.2).</param>
    /// <param name="OrSelf">"This creature or another ...": the source's own departure triggers it, whatever
    /// <see cref="What"/> says. One event, one trigger.</param>
    /// <param name="OneOrMore">"One or more ...": one trigger for those that leave together (CR 603.2c).</param>
    /// <param name="PrintedReference">The words that name the source in "this creature or another" (CR 201.5).</param>
    public sealed record ObjectLeaves(TriggerPlayer Whose, ObjectFilter What, DepartureEvent To, bool Another = false,
        bool OrSelf = false, bool OneOrMore = false, string? PrintedReference = null) : TriggerDef
    {
        /// <summary>"Enchanted creature", "equipped creature": only the permanent the source is attached to as that permanent
        /// leaves (CR 303.4, 301.5, 603.10a), whether or not the source leaves with it.</summary>
        public Affected.AttachedHost? Host { get; init; }

        /// <summary>Whose graveyard the card enters, independent of who controlled it (CR 400.3).</summary>
        internal TriggerPlayer? GraveyardOf { get; init; }

        /// <summary>The line is spelled "When": an Aura's one-time wording. It changes nothing about the event.</summary>
        public bool SaysWhen { get; init; }

        internal override string Words => CardText.Families.ObjectLeavesWords.Of(this) ?? "an object leaves the battlefield";

        // The batch return games prove the rider across separate returns in a turn (CR 603.2, 603.2c).
        internal override bool SupportsOnceEachTurn => OneOrMore && To == DepartureEvent.ReturnsToHand;

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            !OneOrMore ? new DepartureWatch(this)
            : To == DepartureEvent.ReturnsToHand ? new BatchedTriggerCondition(new DepartureWatch(this))
            : new OneOrMoreDepartureWatch(this);

        // The order is the cheap tests first: the zone, whose it was, "another", and only then the layered reads of the filter.
        internal bool Matches(CardMovedEvent move, ITriggeredAbility ability)
        {
            var destination = To switch
            {
                DepartureEvent.ReturnsToHand => ZoneType.Hand,
                DepartureEvent.Leaves when GraveyardOf is null => (ZoneType?)null,
                _ => ZoneType.Graveyard,
            };
            if (destination is { } zone && move.ToZone != zone) return false;
            if (move.DepartedCard is not Permanent leaving) return false;
            var you = Triggers.You(ability, ability.Controller);
            if (GraveyardOf is { } whose && !WhoseIsMet(whose, move.ArrivedCard.Owner, you)) return false;
            // CR 603.10a: the source and its host are still joined, or the event remembers that they were.
            if (Host is not null && (ability.Source is not Permanent attachment || !move.LeftWithAttached(attachment))) return false;
            var isSource = ReferenceEquals(leaving, ability.Source);
            if (!(OrSelf && isSource))
            {
                if (Another && isSource) return false;
                if (!WhoseIsMet(Whose, move.LkiController, you)) return false;
                var bearer = ability.Source as Permanent;
                // Nothing has moved yet, so the settled characteristics of the battlefield are those each object had as it
                // left (CR 603.10a).
                var scope = new Effects.LiveScope(bearer, you, bearer?.ActiveEffects ?? leaving.ActiveEffects)
                    { AtDeclaration = true };
                if (!Effects.LiveDefinition.Matches(What, scope, leaving)) return false;
            }

            if (!OneOrMore && ability is TriggeredAbility firing && move.DepartingObject is { } departed)
                firing.SetTriggeringObject(leaving, departed);
            return true;
        }

        // CR 109.5, 102.3: "you" is the ability's controller as it triggers, and an opponent is on the other side.
        private static bool WhoseIsMet(TriggerPlayer whose, Player? player, Player you) => player is not null && whose switch
        {
            TriggerPlayer.You => ReferenceEquals(player, you),
            TriggerPlayer.AnOpponent => ContextOpponents.AreOpposed(you, player),
            _ => true,
        };
    }

    /// <summary>The watch for <see cref="ObjectLeaves"/> (CR 603.10a). It holds the words and nothing of a game, so a copy of
    /// the game carries it.</summary>
    private class DepartureWatch(ObjectLeaves words) : ICopiableRulesTrigger
    {
        public Type EventType => typeof(CardMovedEvent);
        ZoneTriggerTiming ITriggerCondition.ZoneTiming => ZoneTriggerTiming.LookBack;
        ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent occurrence) =>
            occurrence is CardMovedEvent { LeavesBattlefield: true } ? ZoneTriggerTiming.LookBack : ZoneTriggerTiming.Inapplicable;

        public bool Matches(GameEvent occurrence, ITriggeredAbility ability) =>
            occurrence is CardMovedEvent { LeavesBattlefield: true } move && words.Matches(move, ability);
    }

    // CR 603.2c: one firing for those that leave together.
    private sealed class OneOrMoreDepartureWatch(ObjectLeaves words) : DepartureWatch(words), IBatchedTriggerCondition;
}
