using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Game;

/// <summary>
/// CR 103.6 — the actions cards allow from an opening hand, after mulligans. The driver asks seat by seat, the starting
/// player first; a seat with two different cards says in which order it takes them, then answers each card yes or no.
/// A card that begins on the battlefield is put there and was not cast (CR 103.6a). A revealed card stays revealed until
/// this object is disposed, before the first turn begins (CR 103.6b), and its delayed triggered ability is registered
/// (CR 603.7). A card that is not taken is told to nobody.
/// </summary>
internal sealed class OpeningHandActions(
    IReadOnlyDictionary<Player, IPlayerAgent> agents,
    ZoneService zones,
    TriggerManager? triggers,
    IEventBus bus,
    Func<Player, GameContext> contextFor) : IDisposable
{
    private readonly List<IDisposable> _reveals = [];

    public async Task TakeAsync(Player seat, IReadOnlyList<ICard> openingHand, CancellationToken ct)
    {
        if (!agents.TryGetValue(seat, out var agent) || agent is null || seat.HasLost) return;

        // Placements first: the order offered to a seat, and the one it keeps when it has nothing to say.
        var actions = openingHand
            .SelectMany(card => card.Abilities.OfType<OpeningHandAbility>().Select(ability => (Card: card, ability.Action)))
            .OrderBy(entry => entry.Action.Effect is not null)
            .ToList();
        if (actions.Count == 0) return;

        var decisions = AgentDecisions.Of(agent);
        if (actions.Select(entry => entry.Card.Name).Distinct(StringComparer.Ordinal).Skip(1).Any())
        {
            var order = await decisions.Ask(new ChooseOrder<ICard>(seat,
                new DecisionContext(DecisionReason.OpeningHandOrder, "Order your opening-hand actions"),
                actions.Select(entry => entry.Card).Distinct().ToList()), ct).ConfigureAwait(false);
            var at = order.Select((card, index) => (card, index)).ToDictionary(entry => entry.card, entry => entry.index);
            actions = actions.OrderBy(entry => at.GetValueOrDefault(entry.Card, int.MaxValue)).ToList();
        }

        foreach (var (card, action) in actions)
        {
            // CR 800.4a: a player who left during a question takes nothing more.
            if (seat.HasLost) return;
            if (card.Zone != ZoneType.Hand) continue;
            var placing = action.Effect is null;
            if (!await decisions.Ask(new YesNo(seat, new DecisionContext(DecisionReason.May, placing
                    ? $"Begin with {card.Name} on the battlefield?"
                    : $"Reveal {card.Name} from your opening hand?")
                {
                    Intent = placing ? BotIntent.OpeningHandLeyline : BotIntent.CardAdvantage,
                    SourceName = card.Name,
                }), ct).ConfigureAwait(false) || seat.HasLost)
                continue;

            if (placing)
            {
                // CR 113.5 — put onto the battlefield, not cast (Containment Priest).
                if (card is Card concrete) concrete.SetWasCast(false);
                // CR 614.12: a choice made as it enters is asked of this player.
                var entry = ResolutionContext.For(seat, agent, contextFor(seat), chosenTargets: null, ct);
                await zones.MoveCardAsync(card, ZoneType.Hand, ZoneType.Battlefield, entry, seat).ConfigureAwait(false);
                continue;
            }

            _reveals.Add(HandReveals.RevealToAll([card]));
            await bus.PublishAsync(new CardRevealedEvent(card, seat, ZoneType.Hand, card.Name)).ConfigureAwait(false);
            Schedule(seat, card, action);
        }
    }

    public void Dispose()
    {
        foreach (var reveal in _reveals) reveal.Dispose();
        _reveals.Clear();
    }

    // CR 603.7b: the delayed ability triggers once, the next time its moment comes.
    private void Schedule(Player revealer, ICard card, OpeningHandActionDef action)
    {
        ITriggerCondition condition = action.Moment switch
        {
            OpeningHandMoment.YourFirstUpkeep => Triggers.OnStepBegin(revealer, StepStateType.Upkeep),
            OpeningHandMoment.YourFirstMainPhase => Triggers.OnStepBegin(revealer, StepStateType.PreCombatMain),
            OpeningHandMoment.TheFirstUpkeep =>
                new EventTriggerCondition<StepStartedEvent>(static (e, _) => e.StepType == StepStateType.Upkeep),
            _ => throw new InvalidOperationException($"{card.Name}: {action.Moment} schedules nothing."),
        };
        var effect = action.Effect!;
        triggers?.RegisterDelayed(new DelayedTriggeredAbility(card, revealer, condition, About.NoObject,
            effects: [new Effect($"{card.Name}: opening-hand reveal", resolution => effect.Resolve(new EffectContext(resolution, card)))]));
    }
}
