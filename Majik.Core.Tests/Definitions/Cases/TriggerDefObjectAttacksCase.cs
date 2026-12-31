using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefObjectAttacksCase : RecordCase<TriggerDef.ObjectAttacks>
{
    protected override TriggerDef.ObjectAttacks Make() => new(ObjectFilter.Is(CardSubtype.Dragon), TriggerPlayer.APlayer)
    {
        Another = true, Against = TriggerDef.AttackedSide.YouOrYourPlaneswalker, SaysWhen = true,
    };
}
