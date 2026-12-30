using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Holds a permanent whose mandatory upkeep damage would finish its own controller on the next
/// circuit of the table, while an opponent can survive the same damage (CR 503.1a, 603.3a, 704.5a).</summary>
internal static class UpkeepDamageWorth
{
    internal static bool RefusesCast(GameContext game, Player caster, ICard card)
    {
        if (!LifeLossRule.IsLow(caster) || card is not Permanent { Definition.Faces: [var face] }) return false;
        var toCaster = 0;
        var toOthers = 0;
        for (var index = 0; index < face.Abilities.Count; index++)
        {
            if (face.Abilities[index] is not TriggeredAbilityDef
                {
                    When: TriggerDef.EachUpkeep, Optional: false, If: null,
                    Effect: EffectDef.DealDamage { Dealer: null, Amount: QuantityDef.Fixed amount } damage,
                }) continue;

            if (damage.Recipient is Affected.TriggeringPlayer) toOthers += amount.Value;
            else if (damage.Players == DamagedPlayers.You) toCaster += amount.Value;
        }

        if (toCaster == 0 && toOthers == 0) return false;
        var remainingSeats = game.AllPlayers.Count(seat => seat.IsInGame);
        if (toCaster * remainingSeats + toOthers < caster.LifeTotal) return false;
        foreach (var opponent in game.Opponents)
            if (opponent.IsInGame && opponent.LifeTotal > toOthers) return true;
        return false;
    }
}
