using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Evaluate an offered shared activation from the seat making the choice (CR 602.2a).</summary>
internal sealed class SharedActivation() : ActivationCheck(224, 124)
{
    internal static bool IsOnBattlefield(GameContext game)
    {
        for (var seat = 0; seat < game.AllPlayers.Count; seat++)
        {
            var player = game.AllPlayers[seat];
            if (!player.IsInGame) continue;
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
                if (cards[i].IsPresentOnBattlefield && ActivationPermission.MayInviteOthers(cards[i]))
                    return true;
        }

        return false;
    }

    internal override void AddCandidates(Player self, ref List<IActivatedAbility>? candidates)
    {
        if (self.Game is not { } game) return;
        for (var seat = 0; seat < game.Players.Count; seat++)
        {
            var player = game.Players[seat];
            if (player == self || !player.IsInGame) continue;
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                if (!card.IsPresentOnBattlefield || !ActivationPermission.MayInviteOthers(card)) continue;
                var abilities = card.Abilities;
                for (var j = 0; j < abilities.Count; j++)
                    if (abilities[j] is ActivatedAbility { AnyPlayerMayActivate: true } ability)
                        (candidates ??= []).Add(ability);
            }
        }
    }

    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        Worth(ability, game) is not false
        && (ability is not ActivatedAbility { AnyPlayerMayActivate: true }
            || ActivationLegality.Check(ability, self, game).IsValid);

    internal override bool Reconsiders(IActivatedAbility ability) => ability is ActivatedAbility
    {
        Definition: ActivatedAbilityDef { Timing: { AnyPlayerMayActivate: true, Window: ActivationWindow.YourDrawStep },
            Effect: EffectDef.Draw }
            or ActivatedAbilityDef
            {
                Timing.AnyPlayerMayActivate: true, Effect: EffectDef.ModifyPt
                { Who: Affected.ThisObject, Power: QuantityDef.Fixed { Value: < 0 }, Toughness: not QuantityDef.Fixed { Value: < 0 } },
            },
    };

    internal static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility
            {
                AnyPlayerMayActivate: true, Definition: ActivatedAbilityDef frame, Source: Permanent source,
            }) return null;

        var self = game.Self;
        if (frame is { Timing.Window: ActivationWindow.YourDrawStep, Effect: EffectDef.Draw { Count: QuantityDef.Fixed draw } })
        {
            var cost = ActivationLegality.PreviewManaCost(ability, self);
            return game.ActivePlayer == self && game.CurrentPhase == StepStateType.Draw
                && self.Zones.Library.Count > draw.Value
                && !PaymentOfferPolicy.ManaIsWantedForACard(self, cost, cost.CheapestTotal, protectCheaperSpells: true);
        }

        // Every seat may answer the same position, so an effect that another seat already paid for is not bought again.
        if (frame.Effect is EffectDef.ReturnSelfToOwnersHand or EffectDef.ReturnToOwnersHand or EffectDef.ModifyPt
            && ContextOpponents.AreOpposed(self, source.Controller)
            && SourceActionActivation.IsPending((ActivatedAbility)ability, source, game)) return false;

        if (frame.Effect is EffectDef.ReturnSelfToOwnersHand or EffectDef.ReturnToOwnersHand { Who: Affected.ThisObject })
            return ContextOpponents.AreOpposed(self, source.Controller) ? CanRemoveBlocker(source, game)
                : ReturnToHandActivationPolicy.WorthActivating((ActivatedAbility)ability, self, game);

        if (frame.Effect is EffectDef.ModifyPt { Who: Affected.ThisObject, Power: QuantityDef.Fixed { Value: < 0 } weaker }
            && ContextOpponents.AreOpposed(self, source.Controller)
            && SavesTheGame(source, weaker.Value * (frame.Costs is [CostDef.Discard] ? self.Zones.Hand.Count : 1), game))
            return true;

        if (frame.Effect is EffectDef.ModifyPt
            {
                Who: Affected.ThisObject, Toughness: QuantityDef.Fixed { Value: < 0 } shrink,
            } && ContextOpponents.AreOpposed(self, source.Controller))
            return WouldKillWithShrink(source, shrink.Value, game);

        // A supported value or a board change already judged by a policy can also benefit a guest.
        return InstructionWorth.ActivationGain(ability, game) is > 0
            || TurnChangePolicy.Judges(ability) && TurnChangePolicy.WorthActivating(ability, game);
    }

    private static bool CanRemoveBlocker(Permanent source, GameContext game)
    {
        if (game.ActivePlayer != game.Self || game.CurrentPhase != StepStateType.DeclareAttackers
            || source.IsTapped || !ContextOpponents.AreOpposed(game.Self, source.Controller)
            || game.Combat is not { } combat) return false;
        foreach (var attacker in combat.AttackingCreatures())
            if (combat.DefendingPlayerOf(attacker) == source.Controller
                && BlockLegality.CanBlock(source, attacker, game.Self.Game?.Services.Effects))
                return true;
        return false;
    }

    // CR 510.1c. The unblocked attackers would take the bot's last life now, and wouldn't with this one that much weaker.
    private static bool SavesTheGame(Permanent source, int change, GameContext game)
    {
        if (game.CurrentPhase != StepStateType.DeclareBlockers || game.Combat is not { CombatDamageDealt: false } combat) return false;
        var (now, after, attacks) = (new OpponentThreat.Harm(), new OpponentThreat.Harm(), false);
        foreach (var attacker in combat.AttackingCreatures())
        {
            if (combat.IsBlocked(attacker) || !ReferenceEquals(combat.DefenderOf(attacker), game.Self)) continue;
            var damage = OpponentThreat.AttackDamage(attacker);
            now += OpponentThreat.HarmOf(attacker, damage);
            attacks |= attacker == source;
            after += OpponentThreat.HarmOf(attacker, attacker == source ? Math.Max(0, damage + change) : damage);
        }
        return attacks && now.Kills(game.Self) && !after.Kills(game.Self);
    }

    private static bool WouldKillWithShrink(Permanent source, int change, GameContext game)
    {
        var toughness = source.GetEffectiveToughness();
        if (toughness + change <= 0) return toughness > 0;
        if (CombatAbilities.HasKeyword(source, "Indestructible")) return false;
        var damage = source.MarkedDamage;
        if (game.CurrentPhase == StepStateType.DeclareBlockers && game.Combat is { CombatDamageDealt: false } combat)
        {
            foreach (var opponent in combat.BlockersOf(source).Concat(combat.AttackersBlockedBy(source)))
                if (opponent.Controller == game.Self)
                    damage += Math.Max(0, opponent.CombatDamagePower());
        }

        return damage < toughness && damage >= toughness + change;
    }
}
