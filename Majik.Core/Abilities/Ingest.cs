using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.Core.Simulation;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 702.115a — ingest: "Whenever this creature deals combat damage to a
/// player, that player exiles the top card of their library." Each instance
/// triggers separately (CR 702.115b). Built only through
/// <see cref="KeywordTriggers"/>.
/// </summary>
public static class Ingest
{
    internal const string Keyword = "Ingest";
    /// <summary>The ingest trigger of <paramref name="source"/>.</summary>
    public static TriggeredAbility Build(Permanent source, Player controller) => Build(source, controller, restored: null);

    internal static TriggeredAbility Build(Permanent source, Player controller, TriggerIdentity? restored)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(controller);
        return new TriggeredAbility(
            restored,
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
            activeZones: new[] { ZoneType.Battlefield }) { KeywordName = Keyword, Program = TriggerProgram.OfKeyword(Keyword) };
    }
}
