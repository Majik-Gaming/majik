using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

internal static class WatchedDamageTargets
{
    internal static Permanent? PreferredHost(ICard aura, Player you, TargetRequest request) =>
        RewardsItsHostsHits(aura)
            ? request.LegalCandidates.OfType<Permanent>().Where(host => host.Controller == you && IsAttacker(host))
                .MaxBy(host => host.CombatDamagePower())
            : DefensiveLifeHost(aura, you, request);

    internal static bool RewardsItsHostsHits(ICard aura) => aura is Card { Definition.Faces: [var face, ..] }
        && face.Abilities.OfType<TriggeredAbilityDef>().Any(frame => frame.When is TriggerDef.WatchedDamage
            { By.Host.Attachment: Attachment.Enchanted, To.Kind: DamageSubjectKind.Player }
            && frame.Effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target }
            && frame.Targets.Count == 1 && frame.Targets[0].Filter is TriggeringPlayerPermanentSelector);

    internal static bool GivesOpponentAnotherEntry(GameContext view, Permanent target) =>
        target is { Owner: { } owner, Controller: { } controller, IsToken: false }
        && ContextOpponents.AreOpposed(view.Self, owner) && ContextOpponents.AreOpposed(view.Self, controller)
        && EntryReturnPolicy.HasEntryWorthRepeating(target, view.Self, view.AllPlayers);

    // CR 119.9, 603.2: this pure life trigger pays the Aura's controller even if its host is an opponent's.
    // With no attacker of our own, use the biggest opposing attacker to recover the life it would take.
    internal static Permanent? DefensiveLifeHost(ICard aura, Player you, TargetRequest request)
    {
        if (!IsDefensiveLifeAura(aura)) return null;
        var creatures = request.LegalCandidates.OfType<Permanent>();
        if (creatures.Any(host => host.Controller == you && IsAttacker(host))) return null;
        return creatures.Where(host => ContextOpponents.AreOpposed(you, host.Controller) && IsAttacker(host))
            .MaxBy(host => host.CombatDamagePower());
    }

    internal static bool IsDefensiveLifeAura(ICard aura) => aura is Card { Definition.Faces: [var face, ..] }
        && face.Abilities is [
            CardText.Families.EnchantCreatureFamily.EnchantCreatureDef,
            TriggeredAbilityDef { If: null, Optional: false,
                When: TriggerDef.WatchedDamage { By.Host: not null, To.Kind: DamageSubjectKind.Any, Receiving: false },
                Effect: EffectDef.GainLife { Who: null or Drawers.You } }];

    internal static bool IsAttacker(Permanent host) => host.CombatDamagePower() > 0 && BlockLegality.CanAttack(host, out _);

    internal static bool HarmsHost(ICard card)
    {
        if (card is not Card { Definition.Faces: [var face, ..] }) return false;
        foreach (var ability in face.Abilities)
            if (ability is TriggeredAbilityDef { When: TriggerDef.WatchedDamage { NamedPermanent.Host: not null }, Effect:
                EffectDef.Destroy { Who: Affected.TriggeringPermanent }
                or EffectDef.DealDamage { Recipient: Affected.TriggeringPermanent or Affected.TriggeringPermanentController }
                or EffectDef.LoseLife { Who: LifeLosers.ItsController or LifeLosers.ThatCreaturesController } })
                return true;
        return false;
    }
}
