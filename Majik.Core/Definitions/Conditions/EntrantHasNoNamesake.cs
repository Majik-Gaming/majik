using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>The entrant shares no name with another creature you control or a creature card in your graveyard
    /// (CR 201.2a, 603.4). A nontoken creature that dies is a new object in the graveyard (CR 400.7), which can
    /// share a name with the entrant's last battlefield object (CR 608.2h).</summary>
    public sealed record EntrantHasNoNamesake : ConditionDef
    {
        internal override bool AsksTheEventObject => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("The name comparison needs the exact object named by the entry.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => static firing =>
        {
            if (firing.TriggeringObject is not { } entrant || entrant.BattlefieldNames is not { } names) return false;
            if (names.IsEmpty) return true; // CR 201.2a: an object without a name shares no name.

            var zones = firing.Controller.Zones;
            return !HasNamesake(zones.Battlefield.CardsView, names, except: entrant.Object)
                && !HasNamesake(zones.Graveyard.CardsView, names, cardsOnly: true);
        };

        private static bool HasNamesake(IReadOnlyList<ICard> cards, ObjectNames names,
            ObjectRef? except = null, bool cardsOnly = false)
        {
            for (var i = 0; i < cards.Count; i++)
                // CR 108.2b, 111.7: a token can still exist in the graveyard when the entry is checked.
                if (cards[i] is Card card && card.Ref != except && (!cardsOnly || card is not Permanent { IsToken: true })
                    && CurrentCharacteristics.HasType(card, CardType.Creature)
                    && names.Shares(CardNames.Current(card)))
                    return true;
            return false;
        }
    }
}
