using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot activates an ability whose whole effect destroys or exiles chosen battlefield targets (CR 701.8, 701.13a),
/// shared by every bot: only when an opponent has a permanent that would leave for it. Its own permanents are legal
/// targets too (CR 115.1), so with nothing else there the bot would have to take one. Not a rule of the game: activating
/// stays legal (CR 602.2), only the bot does not propose it. A cost that sacrifices a chosen permanent is weighed by
/// <see cref="CreatureSacrificeActivationPolicy"/>, over the same permanents.
/// </summary>
public static class TargetedRemovalActivationPolicy
{
    /// <summary>False when <paramref name="ability"/> is judged here and removes nothing of an opponent's now.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(game);
        return ability is not ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: ICard source }
            || PicksOf(frame) is not { } picks || ability.Costs.OfType<ISacrificeChoiceCost>().Any()
            || Removable(frame, picks, source, game.Self, game.AllPlayers).Any(InReach(game, (ActivatedAbility)ability));
    }

    // CR 601.2b, 601.2c: with an announced X only the targets of an X that can be paid count.
    private static Func<Permanent, bool> InReach(GameContext game, ActivatedAbility ability)
    {
        if (ability.TargetRequests is not [{ ReadsAnnouncedX: true } or { CountIsX: true }]
            || ActivationTargetPreview.Single(ability, game, game.Self.Game?.Services.Effects) is not { } offer) return static _ => true;
        var reached = offer.LegalCandidates.ToHashSet(ReferenceEqualityComparer.Instance);
        return reached.Contains;
    }

    /// <summary>What the ability's one target may be, or null when it is no such removal.</summary>
    internal static ObjectFilter? PicksOf(ActivatedAbilityDef frame) =>
        frame is { Effect: EffectDef.Destroy { Who: Affected.Target } or EffectDef.Exile { Who: Affected.Target },
            Targets: [{ Filter: var aimed }] }
            && (aimed is AnnouncedXSelector bounded ? bounded.Basis : aimed) is ZoneSelector { Zone: ZoneType.Battlefield } picks
            ? picks.Filter : null;

    /// <summary>The opponents' permanents the ability may target and would remove: not one that is leaving already, nor
    /// one that "destroy" leaves there (CR 122.1c, 702.12b).</summary>
    internal static IEnumerable<Permanent> Removable(ActivatedAbilityDef frame, ObjectFilter picks, ICard source, Player self,
        IReadOnlyList<Player> players)
    {
        var scope = new LiveScope(source as Permanent, self, self.Game?.Services.Effects);
        var destroys = frame.Effect is EffectDef.Destroy;
        return players.Where(p => !ReferenceEquals(p, self) && !p.HasLost)
            .SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .Where(p => LiveDefinition.Matches(picks, scope, p) && SacrificeGain.CanTarget(p, self, source)
                && !(destroys && ShieldCounter.SurvivesDestroy(p)) && !SacrificeSituation.IsDoomed(p));
    }
}
