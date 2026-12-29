using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"Whenever one or more creature cards leave your graveyard" (CR 603.2c, 603.10a): one firing for each move
    /// that takes one or more cards of these types out of the graveyard of the ability's controller, whatever their new
    /// zone. The cards are read as they were in the graveyard. No types means any card.</summary>
    public sealed record YourGraveyardDepartures(Seq<CardType> Types) : TriggerDef
    {
        internal override string Words => "cards leave your graveyard";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => new Watch(Types);

        // It holds the words and nothing of a game, so a copy of the game carries it.
        private sealed class Watch(Seq<CardType> types) : ICopiableRulesTrigger, IBatchedTriggerCondition
        {
            public Type EventType => typeof(CardMovedEvent);
            ZoneTriggerTiming ITriggerCondition.ZoneTiming => ZoneTriggerTiming.LookBack;
            ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent occurrence) =>
                Left(occurrence) is null ? ZoneTriggerTiming.Inapplicable : ZoneTriggerTiming.LookBack;

            public bool Matches(GameEvent occurrence, ITriggeredAbility ability) =>
                Left(occurrence) is { } move && ReferenceEquals(move.DepartedCard.Owner, ability.Controller)
                && (types.Count == 0 || types.Any(move.LkiHasType));

            private static CardMovedEvent? Left(GameEvent occurrence) =>
                occurrence is CardMovedEvent { FromZone: ZoneType.Graveyard } move && move.ToZone != ZoneType.Graveyard
                    ? move : null;
        }
    }
}
