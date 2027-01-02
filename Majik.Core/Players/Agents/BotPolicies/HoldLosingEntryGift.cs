using Majik.Core.Cards;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 603.6a. Price the mandatory transfer of other permanents against the entrant.</summary>
internal sealed class HoldLosingEntryGift() : CastHold(250, 250)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Card is not Permanent { Definition: { } printed } entrant) return false;
        var abilities = printed.Faces[0].Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbilityDef
                {
                    Optional: false, If: null, When: TriggerDef.EntersSelf,
                    Effect: EffectDef.GainControl { Who: Affected.Each, Recipient: Drawers.Target } gift,
                } trigger) continue;
            return BorrowedCreaturePolicy.GiftGain(gift, gift, cast.Game, entrant, trigger.Targets, spell: false)
                < -SacrificeTradePolicy.GiveUpValue(entrant);
        }
        return false;
    }
}
