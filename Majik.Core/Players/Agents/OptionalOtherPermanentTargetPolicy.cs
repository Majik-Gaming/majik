using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Shared bot choice when a single other permanent is optional (CR 115.1d, 603.3d), and which one a
/// required delayed return takes. A delayed return needs a permanent worth resetting, and a destruction needs an
/// opposing permanent worth removing. The client's bot scores a delayed return itself, which also saves a permanent
/// under threat, and asks here only when that names none.</summary>
public static class OptionalOtherPermanentTargetPolicy
{
    public static IReadOnlyList<object>? Pick(GameContext game, TargetRequest request)
    {
        if (PhaseOutPolicy.Pick(game, request) is { } phasing) return phasing;
        if (SourceBoundExileTargetPolicy.Pick(game, request) is { } exile) return exile;
        if (request.Effect is not (EffectDef.Destroy or EffectDef.ExileThenReturn)
            || request is not { MinTargets: 0 or 1, MaxTargets: 1, NotItsSource: true, CopyRetarget: null }) return null;
        var slot = request.RequirementIndex;
        if (request.MinTargets == 0 && request.Effect is EffectDef.Destroy { Who: Affected.Target { JoinedSource: null } target } destroy
            && target.Slot == slot)
            return RequiredTargetsPolicy.BestOpposingPermanent(game, request, destroy.DescribeRecipientChange(), skipDoomed: true);
        if (request.Effect is not EffectDef.ExileThenReturn
            {
                Who: Affected.Target { JoinedSource: null } returned, When: ReturnTime.NextEndStep,
                Tapped: false, With: null,
            } blink || returned.Slot != slot) return null;

        var self = game.Self;
        // The prompt carries the legal candidates. Mixed-controller pools still use the ordinary return scoring.
        foreach (var candidate in request.LegalCandidates)
            if (candidate is not Permanent permanent || permanent.Controller != self && !Recovers(permanent)) return null;
        Permanent? best = null;
        var bestValue = -1;
        foreach (var candidate in request.LegalCandidates)
        {
            if (candidate is not Permanent permanent || !blink.ComesBackUnder(permanent, self)) continue;
            var recovers = permanent.Controller != self;
            var value = SacrificeTradePolicy.GiveUpValue(permanent) + (recovers ? SacrificeGain.Win : 0);
            if (value <= bestValue || !recovers && !WorthResetting(game, permanent)) continue;
            best = permanent;
            bestValue = value;
        }
        return best is not null ? [best] : request.MinTargets == 0 ? [] : null;

        // CR 110.2a: "under your control" brings back the bot's own card that another player controls.
        bool Recovers(Permanent permanent) =>
            blink.Under == ReturnedUnder.You && permanent.Owner == self && !permanent.IsToken;
    }

    private static bool WorthResetting(GameContext game, Permanent permanent)
    {
        if (RequiredTargetsPolicy.StaysTapped(permanent)) return true;
        foreach (var attachment in permanent.Attachments)
            if (attachment.Controller != game.Self && CurrentCharacteristics.HasSubtype(attachment, CardSubtype.Aura)
                && TargetEffect.PermanentAuraPolarity(attachment) == TargetPolarity.Harmful)
                return true;
        return EntryReturnPolicy.HasEntryWorthRepeating(permanent, game.Self, game.AllPlayers);
    }
}
