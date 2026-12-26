using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>CR 310.10, 704.5v-y. Defense, attachments and protector eligibility.</summary>
public sealed class BattleDestroyedCheck : IStateBasedActionCheck
{
    public string Name => "BattleDestroyed";

    public void Find(SbaContext ctx)
    {
        foreach (var battle in ctx.Permanents)
        {
            if (battle.Zone != ZoneType.Battlefield || !battle.IsBattle) continue;
            if (battle.Counters.Count(CounterType.Defense) == 0 && !ctx.HasUnresolvedAbility(battle.Ref))
            {
                ctx.Add(new SendToGraveyard(new(battle), $"Battle {battle.Name} put into graveyard (0 defense)"));
                continue;
            }
            if (battle.Enchanted is not null) ctx.Add(new DetachPermanent(new(battle)));
            if (battle.Controller is not { } controller) continue;
            var siege = CurrentCharacteristics.HasSubtype(battle, CardSubtype.Siege);
            var protector = BattleProtection.Protector(battle);
            var controllerProtectsSiege = siege && protector == controller;
            var missing = protector is null || protector.HasLost;
            if (!controllerProtectsSiege && (!missing || CombatStatus.Of(battle)?.IsBeingAttacked(battle) == true))
                continue;

            ctx.Add(new ChooseProtector(new(battle), controller,
                BattleProtection.Candidates(controller, siege, ctx.Players)));
        }
    }
}
