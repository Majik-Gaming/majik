using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Mana;

namespace Majik.Core.Players.Agents;

/// <summary>What an activated ability that an attachment gives is worth on one bearer, in the points of
/// <see cref="StaticBearerPolicy"/>. Read from the instruction and the bearer alone: a potential attachment never calls
/// back into the bot's ability or spell evaluators.</summary>
internal static class GrantedActivationWorth
{
    private const int Usable = 4;
    private const int UsableLater = 2;
    private const int MostPower = 6;
    private const int MostTapLoss = 3;

    internal static int On(ActivatedAbilityDef ability, Permanent bearer)
    {
        // CR 602.5: a ban on the bearer stops a given ability like one of its own.
        if (bearer.ActiveEffects?.HasActivationRestriction(bearer) == true) return 0;
        // The bearer is the price.
        if (ability.Costs.Any(static cost => cost is CostDef.SacrificeSelf)) return 1;
        var taps = ability.Costs.Any(static cost => cost is CostDef.TapSelf);
        // CR 302.6, 602.5a: a tap ability is more useful on a bearer that can use it immediately.
        var worth = taps && (bearer.IsTapped || !SummoningSicknessTapGate.CanTapForAbility(bearer)) ? UsableLater : Usable;
        if (ability.Effect is EffectDef.DealDamage { Amount: QuantityDef.SourcePower })
            worth += Math.Clamp(bearer.GetEffectivePower(), 0, MostPower);
        else if (taps)
            worth -= TapLoss(bearer);
        else if (TurnChangeRows.Of(ability.Effect) is { Who: Affected.ThisObject } && StaticBearerPolicy.CanAttack(bearer))
            worth++;
        return Math.Max(1, worth);
    }

    // CR 508.1f: a creature that taps for the ability doesn't attack. CR 106.7: a land that taps for it makes no mana.
    private static int TapLoss(Permanent bearer)
    {
        if (StaticBearerPolicy.CanAttack(bearer))
            return bearer.HasEffectiveKeyword("Vigilance") ? 0 : Math.Clamp(bearer.GetEffectivePower(), 0, MostTapLoss);
        return IsTheOnlySourceOfAColor(bearer) ? MostTapLoss : 0;
    }

    private static bool IsTheOnlySourceOfAColor(Permanent land)
    {
        if (land.Controller is not { } controller || !CurrentCharacteristics.HasType(land, CardType.Land)) return false;
        var missing = Makes(land);
        if (missing == ManaTypes.None) return false;
        foreach (var card in controller.Zones.Battlefield.CardsView)
            if (card is Permanent other && other != land && CurrentCharacteristics.HasType(other, CardType.Land))
                missing &= ~Makes(other);
        return missing != ManaTypes.None;
    }

    private static ManaTypes Makes(Permanent land)
    {
        var types = ManaTypes.None;
        foreach (var ability in land.Abilities)
            if (ability is IManaAbility mana) types |= ManaCouldProduce.TypesOf(mana.ManaGenerated);
        return types;
    }
}
