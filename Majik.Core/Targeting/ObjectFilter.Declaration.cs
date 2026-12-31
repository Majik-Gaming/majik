using Majik.Core.Cards.Types;
using Majik.Core.Layers;

namespace Majik.Core.Targeting;

public abstract partial record ObjectFilter
{
    /// <summary>CR 508.1c, 613.11. Count the matching permanents across the battlefield at declaration.</summary>
    internal sealed record DeclarationBattlefieldCount(ObjectFilter Matching, int Minimum) : ObjectFilter
    {
        internal override CharacteristicSet Reads => Matching.Reads;

        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            var remaining = Minimum;
            foreach (var index in scope.View.Board.ExistingBattlefield())
                if (Matching.Matches(scope, scope.View.Board.Objects[index], scope.View.Row(index)) && --remaining == 0)
                    return true;
            return remaining <= 0;
        }
    }

    /// <summary>CR 508.5, 509.1b. The controller must have strictly more than the other player in the proposed pair.</summary>
    internal sealed record ControlsMoreThanCombatOpponent(CardType Type) : LiveOnly;

    internal sealed record ControlsMostPermanents(CardType Type) : LiveOnly;

    /// <summary>CR 205.3m, 702.73a. One creature type must be held in common by the full group.</summary>
    internal sealed record ControlsCreaturesOfOneType(int Minimum) : LiveOnly;
}
