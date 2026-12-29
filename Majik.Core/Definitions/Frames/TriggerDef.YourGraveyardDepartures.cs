using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>"Whenever one or more creature cards leave your graveyard" (CR 603.2c, 603.10a): one firing for each move
    /// that takes one or more cards of these types out of the graveyard of the ability's controller, whatever their new
    /// zone. The cards are read as they were in the graveyard. No types means any card.</summary>
    public sealed record YourGraveyardDepartures(Seq<CardType> Types) : TriggerDef
    {
        internal override string Words => "cards leave your graveyard";

        internal override ITriggerCondition Bind(ICard source, Player builtFor)
        {
            var types = Types.ToArray();
            return new BatchedTriggerCondition(Triggers.OnLeavesGraveyard((e, ability) =>
                ReferenceEquals(e.DepartedCard.Owner, ability.Controller)
                && (types.Length == 0 || types.Any(e.LkiHasType))));
        }
    }
}
