using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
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

    Exiled,
    GraveyardOrExile,
    LeavesWithoutDying,
}

public abstract partial record TriggerDef
{
    /// <summary>
    /// "Whenever [this creature or] [a|an|another] [permanent] [you control] dies", "... is put into a graveyard from the
    /// battlefield", "... leaves the battlefield", "Whenever one or more [permanents] die" and "When enchanted creature dies"
    /// (CR 603.6c, 603.10a, 700.4). It looks back:
    /// <see cref="What"/> is asked of the permanent while it is still on the battlefield, with every permanent leaving at the
    /// same time, so its types, power, counters and controller are those it had as it left, and a source leaving in the same
    /// move sees the others. A singular departure can also name the card where it first arrives (CR 400.7e).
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

        // The earlier owner-graveyard route is used by abilities that function in their own graveyard.
        internal bool WatchFromBattlefield { get; init; }

        /// <summary>The line is spelled "When": an Aura's one-time wording. It changes nothing about the event.</summary>
        public bool SaysWhen { get; init; }

        internal override string Words => CardText.Families.ObjectLeavesWords.Of(this) ?? "an object leaves the battlefield";

        internal override Referent ReferentInInstruction(string words) =>
            !OneOrMore && !OrSelf && OnlyType(What, CardType.Creature)
                && (words.StartsWith(CardText.Families.LoseLifeEffectFamily.ItsController, StringComparison.Ordinal)
                    || words.StartsWith(CardText.Families.LoseLifeEffectFamily.ThatCreaturesController, StringComparison.Ordinal)
                    || CountedAmountRow.SaysACount(words)
                        && (words.EndsWith(CountedSentence.EqualTo + ObjectAmountWords.ItsToughness, StringComparison.Ordinal)
                            || words.EndsWith(CountedSentence.EqualTo + ObjectAmountWords.ItsPower, StringComparison.Ordinal)
                            || words.EndsWith(" equal to that creature's toughness", StringComparison.Ordinal)
                            || words.EndsWith(CountedSentence.EqualTo + ObjectAmountWords.CreaturePower, StringComparison.Ordinal)))
                ? Referent.TriggeringPermanent : base.ReferentInInstruction(words);

        internal override bool SupportsOnceEachTurn => To == DepartureEvent.Dies || OneOrMore && To == DepartureEvent.ReturnsToHand;

        internal bool NamesPlayer => GraveyardOf == TriggerPlayer.APlayer || Whose == TriggerPlayer.AnOpponent;

        private bool DiesOrGoesToGraveyard => To == DepartureEvent.Dies || To == DepartureEvent.PutIntoGraveyard;

        internal bool CanReturnArrival(ReturnTo destination) => !OneOrMore && destination switch
        {
            ReturnTo.Battlefield => DiesOrGoesToGraveyard || To == DepartureEvent.GraveyardOrExile || To == DepartureEvent.Exiled,
            ReturnTo.LibraryTop => To == DepartureEvent.PutIntoGraveyard && GraveyardOf == TriggerPlayer.You,
            ReturnTo.Hand => Host is null && DiesOrGoesToGraveyard,
            _ => false,
        };

        internal bool NamesControllerAs(string words) => !OneOrMore && !OrSelf && words switch
        {
            "that artifact's controller" => OnlyType(What, CardType.Artifact),
            "that land's controller" => OnlyType(What, CardType.Land),
            "that creature's controller" or "the creature's controller" => OnlyType(What, CardType.Creature),
            _ => false,
        };

        internal static bool OnlyType(ObjectFilter filter, CardType type) => filter switch
        {
            ObjectFilter.HasCardType named => named.Type == type,
            ObjectFilter.And both => OnlyType(both.A, type) || OnlyType(both.B, type),
            ObjectFilter.Or either => OnlyType(either.A, type) && OnlyType(either.B, type),
            _ => false,
        };

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            OneOrMore ? new OneOrMoreDepartureWatch(this) : new DepartureWatch(this);

        // The order is the cheap tests first: the zone, whose it was, "another", and only then the layered reads of the filter.
        internal bool Matches(CardMovedEvent move, ITriggeredAbility ability)
        {
            if (!LeavesFor(move.ToZone)) return false;
            if (move.DepartedCard is not Permanent leaving) return false;
            var you = Triggers.You(ability, ability.Controller);
            var bearer = ability.Source as Permanent;
            if (!NamesLeaving(leaving, bearer, move.ArrivedCard.Owner, move.LkiController, you,
                Host is null || bearer is not null && move.LeftWithAttached(bearer))) return false;

            if (!OneOrMore && ability is TriggeredAbility firing)
            {
                if (move.DepartingObject is { } departed)
                    firing.SetTriggeringObject(new TriggeringObject.Departure(leaving, departed, move.ToZone));
                if (NamesPlayer) firing.SetTriggeringPlayer(GraveyardOf == TriggerPlayer.APlayer
                    ? move.ArrivedCard.Owner : move.LkiController);
            }
            return true;
        }

        // CR 603.10a. Ask the permanent's characteristics and attachments before anything in the batch moves.
        internal bool NamesLeaving(Permanent leaving, Permanent? bearer, Player? owner, Player? controller, Player you, bool wasHost)
        {
            if (!wasHost || GraveyardOf is { } whose && !WhoseIsMet(whose, owner, you)) return false;
            var isSource = ReferenceEquals(leaving, bearer);
            return OrSelf && isSource || !(Another && isSource)
                && WhoseIsMet(Whose, controller, you)
                && new WatchedSubject(What, Whose, Another, Host).MatchesFilter(leaving, bearer, you, atDeclaration: true);
        }

        internal bool LeavesFor(ZoneType destination) => To switch
        {
            DepartureEvent.ReturnsToHand => destination == ZoneType.Hand,
            DepartureEvent.Exiled => destination == ZoneType.Exile,
            DepartureEvent.GraveyardOrExile => destination is ZoneType.Graveyard or ZoneType.Exile,
            DepartureEvent.LeavesWithoutDying => destination != ZoneType.Graveyard,
            DepartureEvent.Leaves => true,
            _ => destination == ZoneType.Graveyard,
        };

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
