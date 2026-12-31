using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    private sealed record FlashbackGrant(Permanent Source, IAbility Ability, bool DuringYourTurn);

    private List<FlashbackGrant>? _flashbackGrants;
    private (long Generation, Dictionary<Player, bool>? Answers) _effectiveFlashbackGrants = (-1, null);

    internal Action RegisterFlashbackGrant(Permanent source, IAbility ability, bool duringYourTurn)
    {
        var grant = new FlashbackGrant(source, ability, duringYourTurn);
        (_flashbackGrants ??= []).Add(grant);
        _effectiveFlashbackGrants.Generation = -1;
        return () =>
        {
            _flashbackGrants.Remove(grant);
            _effectiveFlashbackGrants.Generation = -1;
        };
    }

    // The fork already carries the battlefield registrations and their undo actions. Bind the receipts
    // to the same provider objects so leaving a zone in the fork withdraws only its own grant.
    private void CarryFlashbackGrantsInto(ContinuousEffectsService copy, SimRebinder rebinder)
    {
        if (_flashbackGrants is not { Count: > 0 } grants) return;
        copy._flashbackGrants = new(grants.Count);
        foreach (var grant in grants) copy._flashbackGrants.Add(rebinder.Bound(grant));
    }

    // CR 611.3a, 613.1f. Index only the registered providers, once per changed board. A permanent's exact
    // attached ability decides whether its registration applies, including when it is copied or suppressed.
    private bool HasFlashbackGrant(Player caster)
    {
        if (_flashbackGrants is not { Count: > 0 } grants || !caster.IsInGame) return false;
        if (_effectiveFlashbackGrants.Generation != Generation)
        {
            var generation = Generation;
            var active = _effectiveFlashbackGrants.Answers ??= new(ReferenceEqualityComparer.Instance);
            active.Clear();
            for (var i = 0; i < grants.Count; i++)
            {
                var grant = grants[i];
                if (grant.Source is not { IsPresentOnBattlefield: true, Controller: { IsInGame: true } player }
                    || !grant.Source.HasAttachedAbility(grant.Ability)) continue;
                // An unconditional grant takes precedence over one that only functions on this seat's turn.
                if (!grant.DuringYourTurn || !active.ContainsKey(player)) active[player] = grant.DuringYourTurn;
            }
            _effectiveFlashbackGrants.Generation = generation;
        }
        return _effectiveFlashbackGrants.Answers!.TryGetValue(caster, out var duringOwnTurn)
            && (!duringOwnTurn || ReferenceEquals(caster, ActivePlayer));
    }

    internal static bool HasStaticFlashbackProvider(Player caster) =>
        caster.Game?.Services.Effects.HasFlashbackGrant(caster) == true;
}
