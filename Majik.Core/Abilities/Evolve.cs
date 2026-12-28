using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>CR 702.100. Each instance uses the ordinary creature-entry watch and the shared intervening condition.</summary>
internal static class Evolve
{
    internal const string Keyword = "Evolve";

    private static readonly TriggerDef.ObjectEnters Entry = new(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature));

    internal static readonly ConditionDef.EntrantComparedWithSource Comparison =
        new(EntrantMeasure.PowerOrToughness, true, new Affected.ThisObject("this creature"), EntrantComparisonWords.ThatCreatureHas);

    private static readonly Func<TriggeredAbility, bool> Check = Comparison.BindTriggerCheck();

    internal static TriggeredAbility Build(Permanent source, Player controller) => Build(source, controller, restored: null);

    internal static TriggeredAbility Build(Permanent source, Player controller, TriggerIdentity? restored) =>
        new(source, controller, Entry.Bind(source, controller),
            effects: [Effect.WithContext($"{source.Name}: {Keyword}", resolution => Grow(source, resolution))],
            activeZones: [ZoneType.Battlefield], targets: null, interveningIf: null, targetRequests: null, activeWhen: null,
            modeRequest: null, damageDivision: null, optionalPrompt: null, interveningIfFor: Check, targetRequestsFor: null,
            restored: restored)
        {
            KeywordName = Keyword,
            Program = TriggerProgram.OfKeyword(Keyword),
        };

    private static void Grow(Permanent binding, ResolutionContext resolution)
    {
        // CR 702.100b, 614.6. One event for a successful placement, regardless of how many counters it put.
        if (resolution.CurrentSource(binding) is { } source
            && CountersService.Add(source, CounterType.PlusOnePlusOne, putBy: resolution.Controller) > 0)
            ResolvingGame.EventBus(resolution, null)?.Publish(new CreatureEvolvedEvent(source));
    }
}
