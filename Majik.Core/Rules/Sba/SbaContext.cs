using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Services;

namespace Majik.Core.Rules.Sba;

/// <summary>Shared views of the unchanged game for one discovery pass (CR 704.3, 704.8).
/// These views may be refilled or released when the pass ends.
/// </summary>
public sealed class SbaContext(
    IReadOnlyList<Player> players, IReadOnlyList<ICard> cards, IEventBus? eventBus,
    ZoneService? zoneService, TriggerManager? triggerManager, ReplacementBus? replacements)
{
    private IReadOnlyList<Permanent>? _permanents;
    public IReadOnlyList<Player> Players { get; private set; } = players;
    public IReadOnlyList<ICard> Cards { get; private set; } = cards;
    public IReadOnlyList<Permanent> Permanents => _permanents ??= BuildPermanents();

    internal List<Permanent>? PermanentBuffer { private get; init; }
    internal IEventBus? EventBus { get; } = eventBus;
    internal ZoneService? Zones { get; } = zoneService;
    internal ContinuousEffectsService? Effects { private get; init; }

    internal IReadOnlyList<Permanent> SpeedCandidates
    {
        get
        {
            if (Effects is { } effects && !effects.MayHaveRuleKeyword(Players, RuleKeyword.StartEngines)) return [];
            var candidates = Permanents;
            if (Effects?.EntryWork is { } work) work.SpeedReads += candidates.Count;
            return candidates;
        }
    }
    internal ReplacementBus? Replacements { get; } = replacements;
    internal bool HasUnresolvedAbility(ObjectRef source) => triggerManager?.HasUnresolvedAbility(source) == true;

    internal List<SbaAction>? Actions { get; private set; }
    internal void Add(SbaAction action) => (Actions ??= []).Add(action);

    internal void Reset(IReadOnlyList<Player> seats, IReadOnlyList<ICard> next)
    {
        Players = seats;
        Cards = next;
        _permanents = null;
        Actions?.Clear();
    }

    private List<Permanent> BuildPermanents()
    {
        var result = PermanentBuffer ?? new List<Permanent>();
        result.Clear();
        for (var i = 0; i < Cards.Count; i++)
            if (Cards[i] is Permanent permanent) result.Add(permanent);
        return result;
    }
}
