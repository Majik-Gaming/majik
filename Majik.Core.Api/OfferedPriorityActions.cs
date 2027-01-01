using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Effects;

namespace Majik.Core.Api;

/// <summary>
/// CR 117.1 / 601.2 / 602.2 — the priority actions the engine offers
/// <c>ctx.Self</c> now, as engine objects: the same list
/// <see cref="PriorityLegalActions"/> sends a person's client
/// (<see cref="Dtos.LegalActionsDto"/>), with each cast option turned into the
/// exact <see cref="PriorityAction.CastSpell"/> the client's
/// <c>CastSpellCommand.CastOptionId</c> dispatches. A bot seat chooses among
/// these instead of deciding for itself what is castable or payable (#3673):
/// timing, casting restrictions, targets and affordability (the engine's own
/// payment search over every untapped source, colours included) are the
/// engine's.
/// <para>
/// Every land, cast option and non-mana ability in the list a person gets is
/// here. Mana abilities are not: the person's list names each source with one
/// <see cref="PriorityLegalActions.ManaKind"/> entry so a client can float
/// mana, but a seat that pays as it casts activates them while paying (CR
/// 605.3a, 601.2g), so there is no separate action to choose.
/// </para>
/// </summary>
public static class OfferedPriorityActions
{
    /// <summary>Pass first, then land plays, casts (one per cast option) and
    /// non-mana activations. Plays with a deadline come first within lands and casts, soonest first.</summary>
    public static IReadOnlyList<PriorityAction> For(GameContext ctx, ContinuousEffectsService? layers = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var self = ctx.Self;
        var offers = PriorityLegalActions.BuildWithOptions(ctx, layers, includeStandaloneMana: false);
        var (dto, options) = offers;
        var result = new List<PriorityAction> { PriorityAction.Pass };

        if (dto.PlayableLandIds.Count > 0)
        {
            // Hand, plus wherever an effect permits a land from: the top of
            // the library, a graveyard, exile (PlayPermissions.Lands, #4946).
            var landsById = self.Zones.Hand.GetCards()
                .Concat(self.Zones.Library.GetCards().Take(1))
                .Concat(self.Zones.Graveyard.GetCards())
                .Concat(ctx.AllPlayers.SelectMany(p => p.Zones.Exile.GetCards()))
                .GroupBy(c => c.InstanceId).ToDictionary(g => g.Key, g => g.First());
            foreach (var id in dto.PlayableLandIds)
                if (landsById.TryGetValue(id, out var land)) result.Add(new PriorityAction.PlayLand(land));
            OrderByDeadline(result, first: 1);
        }

        foreach (var door in offers.Doors.Values)
            result.Add(new PriorityAction.UnlockDoor(door.Room, door.Ordinal));

        // CR 116.2b — turning a face-down permanent face up, a special action.
        foreach (var turnUp in offers.FaceUps.Values)
            result.Add(new PriorityAction.TurnFaceUp(turnUp.Permanent, turnUp.Cost));

        // CR 601.2b — each offered way to cast, with the costs it casts with.
        var firstCast = result.Count;
        foreach (var option in options)
        {
            result.Add(new PriorityAction.CastSpell(
                option.Card, Array.Empty<object>(),
                AlternativeCost: option.Alternative,
                AdditionalCosts: option.Additional,
                MdfcBackFace: option.BackFace)
            {
                LibraryHaste = option.LibraryHaste,
                OffspringOfferId = option.Kind == CastOptions.OffspringKind ? option.Id : null,
                ZonePermissionId = option.ZonePermissionId,
                PermissionLife = option.PermissionLife,
                PricedPermission = option.PricedPermission,
                PermissionOfferId = option.HasOptionalPrice || option.Kind == CastOptions.EvokeKind
                    || option.Alternative is PrintedAlternativeCost price && TurnCastPrice.Of(price.Spec.Keyword) is not null
                    || option.ZonePermissionId is not null && option.Alternative is not FaceDownCastCost
                    ? option.Id : null,
            });
        }
        OrderByDeadline(result, firstCast);

        // CR 602 / 606 — activated and loyalty abilities (mana abilities are
        // activated while paying, CR 605.3a, and are not offered here). The
        // objects are looked up in every zone an offered ability can be in
        // (exile too, for an ability that works there), so no offered
        // ability is dropped here.
        var objects = self.Zones.Hand.GetCards()
            .Concat(self.Zones.Graveyard.GetCards())
            .Concat(self.Zones.Exile.GetCards())
            .Concat(self.Zones.Command.GetCards())
            .Concat(ctx.AllPlayers.SelectMany(p => p.Zones.Battlefield.GetCards()))
            .GroupBy(c => c.InstanceId).ToDictionary(g => g.Key, g => g.First());
        foreach (var reference in dto.ActivatableAbilities)
        {
            if (reference.Kind == PriorityLegalActions.ManaKind) continue;
            if (!objects.TryGetValue(reference.PermanentInstanceId, out var card)) continue;
            var ability = card.Abilities.FirstOrDefault(a => a switch
            {
                LoyaltyAbility l => l.Id == reference.AbilityId,
                IActivatedAbility x => x.Id == reference.AbilityId,
                _ => false,
            });
            switch (ability)
            {
                case LoyaltyAbility loyalty when reference.Kind == PriorityLegalActions.LoyaltyKind:
                    result.Add(new PriorityAction.ActivateLoyaltyAbility(loyalty, Array.Empty<object>()));
                    break;
                case IActivatedAbility activated and not IManaAbility when reference.Kind == PriorityLegalActions.ActivatedKind:
                    result.Add(new PriorityAction.ActivateAbility(activated, Array.Empty<object>()));
                    break;
            }
        }

        return result;
    }

    // Bots keep one land branch and use offer order to break equal scores. Preserve the original order within a deadline.
    private static void OrderByDeadline(List<PriorityAction> actions, int first)
    {
        if (actions.FindIndex(first, static action => Deadline(action) != int.MaxValue) < 0) return;
        var ordered = actions.Skip(first).OrderBy(Deadline).ToArray();
        for (var i = 0; i < ordered.Length; i++) actions[first + i] = ordered[i];
    }

    private static int Deadline(PriorityAction action) => action switch
    {
        PriorityAction.PlayLand land => ExilePlayPermission.PlayPriority(land.Land),
        PriorityAction.CastSpell cast => ExilePlayPermission.PlayPriority(cast.Card),
        _ => int.MaxValue,
    };
}
