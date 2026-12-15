using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 702.115a — ingest: "Whenever this creature deals combat damage to a
/// player, that player exiles the top card of their library." Each instance
/// triggers separately (CR 702.115b). Built only through
/// <see cref="KeywordTriggers"/>.
/// </summary>
public static class Ingest
{
    /// <summary>The ingest trigger of <paramref name="source"/>.</summary>
    public static TriggeredAbility Build(Permanent source, Player controller)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(controller);
        return new TriggeredAbility(
            source: source,
            controller: controller,
            condition: new EventTriggerCondition<CombatDamageDealtEvent>((hit, ability) =>
            {
                if (!ReferenceEquals(hit.Source, source) || hit.TargetPlayer is not { } damaged) return false;
                (ability as TriggeredAbility)?.SetTriggeringPlayer(damaged);
                return true;
            }),
            effects: new IEffect[]
            {
                new Effect($"{source.Name}: Ingest — that player exiles the top card of their library", async rc =>
                {
                    // An empty library has no top card to exile; that is no loss.
                    if (rc.TriggeringPlayer?.Zones.Library.GetCards().FirstOrDefault() is { } top)
                        await Fx.MoveToExileAsync(top, rc).ConfigureAwait(false);
                }),
            },
            activeZones: new[] { ZoneType.Battlefield }) { KeywordName = "Ingest" };
    }
}
