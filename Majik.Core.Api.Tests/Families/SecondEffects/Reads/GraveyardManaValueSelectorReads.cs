using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class GraveyardManaValueSelectorReads : SecondEffectRead<GraveyardManaValueSelector>
{
    internal override ReadFlow Read(GraveyardManaValueSelector node, ref ReadContext read)
    {
        var quantity = node.Maximum switch
        {
            QuantityDef.SourcePower => ("source/power bound", "Power"),
            QuantityDef.TriggeringCombatDamage => ("event/damage bound", "damage prevention"),
            QuantityDef.PlayersAttackedThisCombat => ("combat/player count bound", "attack declaration"),
            QuantityDef.LifeGainedThisTurn => ("controller/life gained bound", "life gain replacement"),
            QuantityDef.ModifiedCreatures => ("controller/modified creature bound", "counters and attachments"),
            _ => ("target/mana value bound", "quantity"),
        };
        read.Add(quantity.Item1, quantity.Item2, ReadTime.Offer);
        read.Add(quantity.Item1, quantity.Item2, ReadTime.Resolve);
        read.Visit(node.Basis, nameof(GraveyardManaValueSelector.Basis), read.Role, ReadTime.Offer);
        read.Visit(node.Basis, nameof(GraveyardManaValueSelector.Basis), read.Role, ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
