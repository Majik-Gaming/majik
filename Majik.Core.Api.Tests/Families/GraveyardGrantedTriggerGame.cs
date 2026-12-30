using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal static class GraveyardGrantedTriggerGame
{
    internal static async Task<bool> Play(TestGame game, Player you, Permanent bearer, TriggeredAbilityDef printed,
        Action afterEvent, bool fires = true)
    {
        var foe = game.Players.First(player => player != you);
        if (printed is { When: TriggerDef.BecomesTarget, Effect: EffectDef.SacrificeSource })
        {
            var spell = SelfBecomesTargetEventGame.Hold(game, foe);
            var before = game.Services.Triggers.PendingCount;
            if (!await game.CastAsync(foe, spell, bearer)) return false;
            var queued = game.Services.Triggers.QueuedSince(before).Any(ability =>
                ability is TriggeredAbility { Definition.Effect: EffectDef.SacrificeSource } && ability.Source == bearer);
            afterEvent();
            await game.ResolveAsync();
            return queued == fires && bearer.Zone == (fires ? ZoneType.Graveyard : ZoneType.Battlefield);
        }

        var ally = (Permanent)game.Place(you, "Grizzly Bears");
        var opposingCreature = (Permanent)game.Place(foe, "Diregraf Ghoul");
        var power = ally.GetEffectivePower();
        var life = you.LifeTotal;
        var opposingLife = foe.LifeTotal;
        var hand = you.Zones.Hand.Count;
        var beganInHand = bearer.Zone == ZoneType.Hand;
        var library = you.Zones.Library.Count;

        if (printed.Effect is EffectDef.Instructions { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draws }, EffectDef.Discard] })
        {
            for (var i = 0; i < draws.Value; i++) game.Place(you, "Island", ZoneType.Library);
            library = you.Zones.Library.Count;
        }
        game.Script(you).OtherTargets = aim => [foe];

        if (printed.When is TriggerDef.EntersSelf)
        {
            if (bearer.IsPresentOnBattlefield) game.Leave(bearer, ZoneType.Hand);
            GraveyardCountArrangement.Move(game, you, bearer, ZoneType.Battlefield);
            if (!bearer.IsPresentOnBattlefield) throw new InvalidOperationException("The fixture did not enter.");
        }
        else game.Leave(bearer, ZoneType.Graveyard);

        afterEvent();
        var discard = you.Zones.Graveyard.Count;
        await game.ResolveAsync();

        if (!fires)
            return you.LifeTotal == life && foe.LifeTotal == opposingLife && ally.GetEffectivePower() == power
                && you.Zones.Library.Count == library && !ally.HasEffectiveKeyword("Trample")
                && !Protection.IsProtectedFrom(ally, opposingCreature);
        return printed.Effect switch
        {
            EffectDef.Sequence { Steps: [EffectDef.ModifyPt { Power: QuantityDef.Fixed bonus }, EffectDef.GrantKeywords] }
                => ally.GetEffectivePower() == power + bonus.Value && ally.HasEffectiveKeyword("Trample")
                    && !opposingCreature.HasEffectiveKeyword("Trample"),
            EffectDef.GrantKeywords { Keywords: [{ Name: "Protection from black" }] }
                => Protection.IsProtectedFrom(ally, opposingCreature)
                    && !Protection.IsProtectedFrom(opposingCreature, opposingCreature),
            EffectDef.DealDamage { Amount: QuantityDef.Fixed damage } => foe.LifeTotal == opposingLife - damage.Value,
            EffectDef.LoseLife { Amount: QuantityDef.Fixed loss } => you.LifeTotal == life - loss.Value,
            EffectDef.Instructions { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draw }, EffectDef.Discard { Count: var cards }] }
                => you.Zones.Library.Count == library - draw.Value && you.Zones.Graveyard.Count == discard + cards
                    && you.Zones.Hand.Count == hand + draw.Value - cards - (beganInHand ? 1 : 0),
            _ => throw new NotSupportedException($"No game for a graveyard-granted {printed.Effect}."),
        };
    }
}
