using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;

namespace Majik.Core.Targeting;

public abstract partial record ObjectFilter
{
    internal static ObjectFilter Modified { get; } = new IsModified();

    /// <summary>CR 700.9. The board's attachment types and controllers are read after layers 2 and 4.</summary>
    internal sealed record IsModified : ObjectFilter
    {
        public override bool Matches(EffectScope scope, BoardObject obj, ObjectCharacteristics now)
        {
            if (!obj.Counters.IsDefaultOrEmpty) return true;
            foreach (var index in scope.View.Board.AttachmentsOf(obj.Ref))
            {
                var attachment = scope.View.Row(index);
                if (CurrentCharacteristics.Modifies(attachment.Subtypes.Contains(CardSubtype.Equipment),
                    attachment.Controller == now.Controller, attachment.Subtypes.Contains(CardSubtype.Aura)))
                    return true;
            }
            return false;
        }

        internal override CharacteristicSet Reads => CharacteristicSet.Subtypes | CharacteristicSet.Controller;
    }
}
