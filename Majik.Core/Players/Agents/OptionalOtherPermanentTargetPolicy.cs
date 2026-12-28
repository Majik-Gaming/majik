using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Shared bot choice when a single other permanent is optional (CR 115.1d, 603.3d). A delayed return
/// needs a permanent worth resetting, and a destruction needs an opposing permanent worth removing.</summary>
public static class OptionalOtherPermanentTargetPolicy
{
    public static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        if (request is not { MinTargets: 0, MaxTargets: 1, NotItsSource: true, CopyRetarget: null,
                Filter: ZoneSelector { Zone: ZoneType.Battlefield } selector }) return null;
        var slot = request.RequirementIndex;
        if (request.Effect is EffectDef.Destroy { Who: Affected.Target { JoinedSource: null } target } destroy
            && target.Slot == slot)
            return RequiredTargetsPolicy.BestOpposingPermanent(game, request, destroy.DescribeRecipientChange(), skipDoomed: true);
        if (request.Effect is not EffectDef.ExileThenReturn
            {
                Who: Affected.Target { JoinedSource: null } returned, When: ReturnTime.NextEndStep,
                Under: ReturnedUnder.Owner, Tapped: false, With: null,
            } blink || returned.Slot != slot || !EntryReturnPolicy.OnlyYours(selector.Filter)) return null;

        var self = game.Self;
        foreach (var candidate in request.LegalCandidates)
            if (candidate is Permanent permanent && permanent.Controller == self && blink.ComesBackUnder(permanent, self)
                && (RequiredTargetsPolicy.StaysTapped(permanent)
                    || permanent.Attachments.Any(attachment => attachment.Controller != self
                        && CurrentCharacteristics.HasSubtype(attachment, CardSubtype.Aura)
                        && TargetEffect.PermanentAuraPolarity(attachment) == TargetPolarity.Harmful)
                    || EntryReturnPolicy.HasEntryWorthRepeating(permanent, self, game.AllPlayers)))
                return [permanent];
        return [];
    }
}
