using System.Collections.Frozen;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Static battlefield bonuses that can disappear between combat damage steps (CR 510.4, 611.3b).</summary>
internal static class StaticGroupPolicy
{
    private static readonly FrozenSet<string> DamageKeywords = new[]
    {
        "Double strike", "Trample", "Trample over planeswalkers", "Deathtouch", "Lifelink", "Indestructible", "Infect", "Wither",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    internal static bool ReachesOtherCombatants(ContinuousEffect effect, CombatantNouns? nouns)
    {
        if (effect is not StaticAbilityEffect || effect is not IDefinedEffect { Def: var definition }
            || definition.Affects is not ZoneSelector { Zone: ZoneType.Battlefield }
                && (definition.Affects is not SourceSelector source || !DeclarationReach.CountsPermanents(source.Filter, nouns)))
            return false;
        foreach (var part in definition.Parts)
        {
            if (part is LayerPart.PtModify or LayerPart.PtSet) return true;
            if (part is not LayerPart.Abilities { Change: AbilityChange.AddAbilities { Added: var added } }) continue;
            foreach (var ability in added)
                if (ability is ProtectionGrantDef || ability is AbilityDef.Keyword keyword && DamageKeywords.Contains(keyword.Name))
                    return true;
        }
        return false;
    }

    internal static bool NeedsDepartureForecast(IReadOnlyList<ContinuousEffect> effects, IReadOnlyList<Player> players,
        Player active, bool futureTurn, CombatantNouns nouns)
    {
        foreach (var effect in effects)
            if (effect is IDefinedEffect { Anchor: { } source, Def: var definition } && ReachesOtherCombatants(effect, nouns)
                && (CanParticipate(source, active, futureTurn) || DeclarationReach.CountsPermanents(definition, nouns)))
                return HasEarlyDamage(players, active, futureTurn);
        return false;
    }

    internal static bool HasEarlyDamage(IReadOnlyList<Player> players, Player active, bool futureTurn)
    {
        foreach (var player in players)
            foreach (var card in player.Zones.Battlefield.CardsView)
                if (card is Permanent permanent && CombatAbilities.HasFirstOrDoubleStrike(permanent)
                    && CanParticipate(permanent, active, futureTurn)) return true;
        return false;
    }

    private static bool CanParticipate(Permanent permanent, Player active, bool futureTurn)
    {
        if (!permanent.IsPresentOnBattlefield || permanent.Controller is not { IsInGame: true } controller
            || !permanent.IsEffectivelyCreature()) return false;
        if (permanent.IsAttacking() || permanent.IsBlocking()) return true;
        if (controller == active)
            return futureTurn ? BlockLegality.CanAttackAfterUntap(permanent, permanent.ActiveEffects, withHaste: true)
                : BlockLegality.CanAttack(permanent, out _);
        return ContextOpponents.AreOpposed(active, controller) && !permanent.IsTapped && !CombatAbilities.HasCantBlock(permanent)
            && permanent.ActiveEffects?.HasRestriction(permanent, CombatRestriction.CannotBlock) != true;
    }
}
