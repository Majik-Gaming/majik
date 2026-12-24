using System.Reflection;
using System.Runtime.ExceptionServices;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Bot.Tests.BotPlay;

/// <summary>What one activated or loyalty ability of a card did in the games.</summary>
public sealed class AbilityCoverage
{
    public required int Index { get; init; }
    /// <summary>The keyword, "loyalty", or the kinds of its costs.</summary>
    public required string Kind { get; init; }
    public int Offered { get; set; }
    /// <summary>Times the bot's own rules let it through to be weighed.</summary>
    public int Weighed { get; set; }
    public int Used { get; set; }
}

/// <summary>What one card did, counted in games.</summary>
public sealed class CardCoverage
{
    public int Games { get; set; }
    public int Hand { get; set; }
    public int Offered { get; set; }
    /// <summary>Games where the bot's own rules let an offer of the card through to be weighed.</summary>
    public int Weighed { get; set; }
    /// <summary>Cast as a spell, or played as a land.</summary>
    public int Played { get; set; }
    public int ManaUsed { get; set; }
    /// <summary>"As this enters" questions answered for the card (CR 614.12).</summary>
    public int EntryChoices { get; set; }
    /// <summary>Games it was in hand at its owner's main phase with an empty stack.</summary>
    public int HeldAtOwnMain { get; set; }
    /// <summary>The most untapped mana sources its owner had at such a moment.</summary>
    public int MostManaWhileHeld { get; set; }
    public List<AbilityCoverage> Abilities { get; set; } = [];

    public AbilityCoverage Ability(int index, string kind)
    {
        var found = Abilities.FirstOrDefault(a => a.Index == index && a.Kind == kind);
        if (found is null) Abilities.Add(found = new AbilityCoverage { Index = index, Kind = kind });
        return found;
    }
}

/// <summary>
/// Records what each card of a game did, by the name its deck lists it under, without changing the
/// game: the events are read, and the offer is asked again after the bot has answered, under a
/// throwaway id source so that it takes no id the game would have. Proved by
/// <c>CoverageRecorderTests</c>: the same seed gives the same game with and without it.
/// </summary>
public sealed class CoverageRecorder
{
    /// <summary>One game's marks of a card; added to the cycle's table as counts of games.</summary>
    private sealed class Marks
    {
        public bool Hand, Offered, Weighed, Played, Mana, HeldAtOwnMain;
        public int MostMana, EntryChoices;
        public readonly Dictionary<(int Index, string Kind), (bool Offered, bool Weighed, bool Used)> Abilities = new();
    }

    private readonly Lock _lock = new();
    private readonly IReadOnlyList<IReadOnlyList<string>> _deckNames;
    private readonly Dictionary<Guid, string> _names = new();
    private readonly Dictionary<string, Marks> _marks = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, PriorityAction> _pending = new();

    public CoverageRecorder(BotPlayGame game) =>
        _deckNames = game.Decks.Select(d => (IReadOnlyList<string>)d.List.Select(e => e.Name).ToList()).ToList();

    /// <summary>Call once the seats hold their libraries and before the game starts.</summary>
    public void Attach(GameFacade facade)
    {
        var seats = facade.Seats.ToArray();
        for (var i = 0; i < seats.Length; i++)
        {
            foreach (var zone in new[] { ZoneType.Library, ZoneType.Hand, ZoneType.Command })
            {
                foreach (var card in seats[i].Zones.GetZone(zone).GetCards())
                {
                    var name = _deckNames[i].FirstOrDefault(n => n == card.Name || n == PrintedNameOf(card)
                        || n.Split(" // ")[0] == PrintedNameOf(card)) ?? PrintedNameOf(card);
                    _names[card.InstanceId] = name;
                    var marks = MarksOf(name);
                    // A commander is in reach from the start (CR 903.8).
                    if (zone == ZoneType.Command) marks.Hand = true;
                    foreach (var (index, ability) in Activated(card))
                        marks.Abilities.TryAdd((index, KindOf(ability)), default);
                }
            }
        }
        facade.EventBus.SubscribeAll(OnEvent);
    }

    private static string PrintedNameOf(ICard card) => card is Card c ? c.PrintedName : card.Name;

    /// <summary>The seat's agent, answering exactly as before, with the recorder looking on.</summary>
    public IPlayerAgent Watch(IPlayerAgent agent)
    {
        var proxy = SeatProxies.Over<SeatRecorder>(agent);
        var recorder = (SeatRecorder)(object)proxy;
        recorder.Recorder = this;
        recorder.Inner = agent;
        return proxy;
    }

    public void AddTo(IDictionary<string, CardCoverage> table)
    {
        lock (_lock)
        {
            foreach (var name in _deckNames.SelectMany(d => d).Distinct(StringComparer.Ordinal))
            {
                if (!table.TryGetValue(name, out var total)) table[name] = total = new CardCoverage();
                total.Games++;
                if (!_marks.TryGetValue(name, out var m)) continue;
                if (m.Hand) total.Hand++;
                if (m.Offered) total.Offered++;
                if (m.Weighed) total.Weighed++;
                if (m.Played) total.Played++;
                if (m.Mana) total.ManaUsed++;
                if (m.HeldAtOwnMain) total.HeldAtOwnMain++;
                total.MostManaWhileHeld = Math.Max(total.MostManaWhileHeld, m.MostMana);
                total.EntryChoices += m.EntryChoices;
                foreach (var ((index, kind), used) in m.Abilities)
                {
                    var ability = total.Ability(index, kind);
                    if (used.Offered) ability.Offered++;
                    if (used.Weighed) ability.Weighed++;
                    if (used.Used) ability.Used++;
                }
            }
        }
    }

    private Marks MarksOf(string name)
    {
        if (!_marks.TryGetValue(name, out var marks)) _marks[name] = marks = new Marks();
        return marks;
    }

    /// <summary>The marks of a card of a deck; null for a token or a copy (CR 707), which no deck
    /// listed. A face standing for its card counts for the card (CR 712.8a).</summary>
    private Marks? Of(object? source)
    {
        if (source is not ICard card) return null;
        if (card is Card { BackFaceOf: { } front }) card = front;
        return _names.TryGetValue(card.InstanceId, out var name) ? MarksOf(name) : null;
    }

    private static IEnumerable<(int Index, object Ability)> Activated(ICard card) => card.Abilities
        .Where(a => a is LoyaltyAbility || (a is IActivatedAbility && a is not IManaAbility))
        .Select((a, i) => (i, (object)a));

    private static string KindOf(object ability) => ability switch
    {
        LoyaltyAbility => "loyalty",
        ActivatedAbility { KeywordName: { } keyword } => keyword,
        IActivatedAbility a => "activated: " + (a.Costs.Count == 0 ? "no cost"
            : string.Join("+", a.Costs.Select(CostName).Distinct().Order(StringComparer.Ordinal))),
        _ => ability.GetType().Name,
    };

    /// <summary>What a cost asks for: the kind of an <see cref="AdditionalCost"/> (tap, sacrifice
    /// this), else the cost's type.</summary>
    private static string CostName(ICost cost) => cost is AdditionalCost additional
        ? additional.CostType.ToString()
        : cost.GetType().Name.Replace("Cost", "", StringComparison.Ordinal);

    private void OnEvent(GameEvent e)
    {
        lock (_lock)
        {
            switch (e)
            {
                case CardDrawnEvent drawn when Of(drawn.Card) is { } m:
                    m.Hand = true;
                    break;
                case CardMovedEvent { ToZone: ZoneType.Hand } moved when Of(moved.Card) is { } m:
                    m.Hand = true;
                    break;
                case CardMovedEvent { ToZone: ZoneType.Battlefield } moved when Of(moved.Card) is { } m:
                    // A land the bot chose to play, not one an effect put onto the battlefield.
                    if (_pending.Values.OfType<PriorityAction.PlayLand>().Any(p => Of(p.Land) == m)) m.Played = true;
                    break;
                case SpellCastEvent cast when Of(cast.Spell.Card) is { } m:
                    m.Played = true;
                    break;
                case ManaAbilityActivatedEvent mana when Of(mana.Source) is { } m:
                    m.Mana = true;
                    break;
                case AbilityActivatedEvent activated when Of(activated.Ability.Source) is { } m:
                    foreach (var chosen in _pending.Values)
                    {
                        object? ability = chosen switch
                        {
                            PriorityAction.ActivateAbility a when ReferenceEquals(a.Ability.Source, activated.Ability.Source) => a.Ability,
                            PriorityAction.ActivateLoyaltyAbility l when ReferenceEquals(l.Ability.Source, activated.Ability.Source) => l.Ability,
                            _ => null,
                        };
                        if (ability is not null) Mark(m, (ICard)activated.Ability.Source, ability, used: true);
                    }
                    break;
            }
        }
    }

    private static void Mark(Marks marks, ICard card, object ability, bool offered = false, bool weighed = false, bool used = false)
    {
        var index = Activated(card).Where(a => ReferenceEquals(a.Ability, ability)).Select(a => (int?)a.Index).FirstOrDefault() ?? -1;
        var key = (index, KindOf(ability));
        marks.Abilities.TryGetValue(key, out var was);
        marks.Abilities[key] = (was.Offered || offered, was.Weighed || weighed, was.Used || used);
    }

    /// <summary>The card an offered action is about, and the ability of an activation.</summary>
    private static (ICard? Card, object? Ability) Subject(PriorityAction action) => action switch
    {
        PriorityAction.PlayLand land => (land.Land, null),
        PriorityAction.CastSpell cast => (cast.Card, null),
        PriorityAction.ActivateAbility a => (a.Ability.Source as ICard, a.Ability),
        PriorityAction.ActivateLoyaltyAbility l => (l.Ability.Source, l.Ability),
        _ => (null, null),
    };

    private void AtPriority(GameContext ctx, PriorityAction chosen)
    {
        IReadOnlyList<PriorityAction> offered, weighed;
        // Asked again only to be read: an id it takes must not be one of the game's.
        using (DeterministicIdScope.Push(new DeterministicIdSource(0)))
        {
            var layers = ctx.AllPlayers.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
                .Select(p => p.ActiveEffects).FirstOrDefault(s => s is not null);
            offered = OfferedPriorityActions.For(ctx, layers);
            weighed = offered.Count > 1 ? LegalActionEnumerator.ForPriority(ctx, ctx.Self) : [];
        }
        lock (_lock)
        {
            _pending[ctx.Self.Id] = chosen;
            foreach (var action in offered) Note(action, weighed: false);
            foreach (var action in weighed) Note(action, weighed: true);
            var ownMain = ctx.ActivePlayer == ctx.Self && ctx.Stack.Count == 0
                && ctx.CurrentPhase is StepStateType.PreCombatMain or StepStateType.PostCombatMain;
            var mana = ownMain ? LegalActionEnumerator.UntappedManaSources(ctx.Self) : 0;
            foreach (var card in ctx.Self.Zones.Hand.GetCards())
            {
                if (Of(card) is not { } m) continue;
                m.Hand = true;
                if (!ownMain) continue;
                m.HeldAtOwnMain = true;
                m.MostMana = Math.Max(m.MostMana, mana);
            }
        }
    }

    /// <summary>The hand a mulligan is asked about. Opening hands and mulligans are dealt with no
    /// draw event (CR 103.5: they are not draws).</summary>
    private void Dealt(IEnumerable<ICard> hand)
    {
        lock (_lock)
        {
            foreach (var card in hand)
            {
                if (Of(card) is { } m) m.Hand = true;
            }
        }
    }

    private void Note(PriorityAction action, bool weighed)
    {
        var (card, ability) = Subject(action);
        if (card is null || Of(card) is not { } m) return;
        if (ability is null)
        {
            // The bot weighs one land play a window, whichever land: none is judged out.
            if (weighed || action is PriorityAction.PlayLand) m.Weighed = true;
            m.Offered = true;
        }
        else Mark(m, card, ability, offered: true, weighed: weighed);
    }

    private void EntryChoice(Decision decision)
    {
        lock (_lock)
        {
            if (Of(decision.Context.Entering ?? decision.Context.Source) is { } m) m.EntryChoices++;
        }
    }

    public class SeatRecorder : DispatchProxy
    {
        internal CoverageRecorder Recorder = null!;
        internal IPlayerAgent Inner = null!;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var name = method!.Name;
            if (name == nameof(IPlayerAgent.ChoosePriorityActionAsync))
                return PriorityAsync((GameContext)args![0]!, (CancellationToken)args[1]!);
            if (name == nameof(IPlayerAgent.ChooseMulliganAsync)) Recorder.Dealt((IReadOnlyList<ICard>)args![1]!);
            if (name == nameof(IEntryDecisionAgent.DecideEntryAsync)) Recorder.EntryChoice((Decision)args![0]!);
            try
            {
                return method.Invoke(Inner, args);
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        private async Task<PriorityAction> PriorityAsync(GameContext ctx, CancellationToken ct)
        {
            var action = await Inner.ChoosePriorityActionAsync(ctx, ct).ConfigureAwait(false);
            Recorder.AtPriority(ctx, action);
            return action;
        }
    }
}
