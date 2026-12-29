using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;

namespace Majik.Core.Primitives;

/// <summary>
/// CR 701.34a — proliferate: "choose any number of permanents and/or players
/// that have a counter, then give each one additional counter of each kind
/// that permanent or player already has." The one implementation every card
/// that prints proliferate uses (Evolution Sage, Karn's Bastion, Sword of
/// Truth and Justice, Tezzeret's Gambit, Yawgmoth, Thran Physician; the guard
/// is <c>ProliferateInventoryTests</c>).
/// <list type="bullet">
///   <item>The candidates are every permanent on every battlefield and every
///   player with at least one counter of any kind (+1/+1, -1/-1, loyalty,
///   poison, energy and the rest).</item>
///   <item>The controller chooses any number of them, none included, through
///   one multi-pick <see cref="IPlayerAgent.ChooseAsync"/> prompt
///   (<see cref="ChoiceKind.PickN"/>, minimum 0). Proliferate does not target
///   (CR 115.10): hexproof and protection do not stop it.</item>
///   <item>Each chosen object gets one more counter of each kind it has,
///   through the counter replacement bus (Hardened Scales, CR 614.1).</item>
/// </list>
/// Bots answer with <see cref="ProliferatePolicy"/>, keyed on
/// <see cref="BotIntent.Proliferate"/>.
/// </summary>
public static class Proliferate
{
    /// <summary>The text of the proliferate prompt.</summary>
    public const string PromptDescription =
        "Proliferate: choose any number of permanents and players with counters";

    /// <summary>
    /// CR 701.34a — the objects proliferate may choose among: the permanents
    /// on <paramref name="players"/>' battlefields with a counter, then the
    /// players with a counter.
    /// </summary>
    public static IReadOnlyList<object> Candidates(IEnumerable<Player> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        var list = players.Where(p => p is { IsInGame: true }).Distinct().ToArray();
        var result = new List<object>();
        foreach (var player in list)
        {
            foreach (var card in player.Zones.Battlefield.CardsView)
                if (card is Permanent { IsPresentOnBattlefield: true } permanent && permanent.Counters.HasAny)
                    result.Add(permanent);
        }
        foreach (var player in list)
        {
            if (player.AllCounters.Count > 0) result.Add(player);
        }
        return result;
    }

    /// <summary>
    /// Proliferate for the resolving ability's controller
    /// (<see cref="ResolutionContext.Controller"/>, or
    /// <paramref name="fallbackController"/> on the context-less legacy path).
    /// Asks the controller's agent which candidates to choose; without an
    /// agent or a live game the choice is <see cref="ProliferatePolicy"/>'s.
    /// Returns the objects that were given counters.
    /// </summary>
    public static async ValueTask<IReadOnlyList<object>> RunAsync(
        ResolutionContext ctx,
        Player? fallbackController = null,
        ReplacementBus? replacements = null,
        IEventBus? eventBus = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var controller = ctx.Controller ?? fallbackController;
        if (controller == null) return Array.Empty<object>();

        // #4187 — the game the effect resolves in, else what the card was built with.
        var bus = ResolvingGame.EventBus(ctx, eventBus) ?? controller.AttachedEventBus;
        var players = ctx.Game?.AllPlayers ?? (IReadOnlyList<Player>)new[] { controller };
        var candidates = Candidates(players);
        if (candidates.Count == 0)
        {
            // CR 701.34a — choosing nothing is still proliferating.
            bus?.Publish(new KeywordActionEvent(Majik.Core.Keywords.KeywordActionFamilies.Proliferate, controller, 1, []));
            return Array.Empty<object>();
        }

        IReadOnlyList<object> chosen;
        if (ctx.Agent is { } agent && ctx.Game is { } game)
        {
            var request = new ChoiceRequest(
                Kind: ChoiceKind.PickN,
                Description: PromptDescription,
                Min: 0,
                Max: candidates.Count,
                Candidates: candidates,
                Intent: BotIntent.Proliferate,
                Optional: true)
            {
                Chooser = controller,
            };
            var answer = await Majik.Core.Decisions.AgentDecisions.Of(agent).Ask(
                Majik.Core.Decisions.DeclarativeChoice.Of(controller, game, request), ctx.Ct).ConfigureAwait(false);
            // The counters are put in the order the objects were offered.
            var selected = answer.ToHashSet(ReferenceEqualityComparer.Instance);
            chosen = candidates.Where(selected.Contains).ToList();
        }
        else
        {
            chosen = ProliferatePolicy.Choose(controller, candidates);
        }

        Apply(chosen, ResolvingGame.Replacements(ctx, replacements) ?? controller.Replacements, bus, controller);
        bus?.Publish(new KeywordActionEvent(Majik.Core.Keywords.KeywordActionFamilies.Proliferate, controller, 1,
            chosen.OfType<ICard>().ToList()));
        return chosen;
    }

    /// <summary>
    /// CR 701.34a — give each of <paramref name="chosen"/> one more counter of
    /// each kind it already has. Kinds are read before any counter is added, so
    /// a replacement that adds a different kind does not add to the list.
    /// </summary>
    public static void Apply(IEnumerable<object> chosen, ReplacementBus? replacements, IEventBus? eventBus = null) =>
        Apply(chosen, replacements, eventBus, putBy: null);

    private static void Apply(IEnumerable<object> chosen, ReplacementBus? replacements, IEventBus? eventBus, Player? putBy)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        using var members = chosen.GetEnumerator();
        if (!members.MoveNext()) return;
        var placements = new List<(object Target, CounterType Kind)>();
        do
        {
            var counters = members.Current switch
            {
                Permanent permanent => permanent.Counters.All,
                Player player => player.AllCounters,
                _ => null,
            };
            if (counters is not null)
                foreach (var (kind, count) in counters)
                    if (count > 0) placements.Add((members.Current, kind));
        } while (members.MoveNext());

        if (placements.Count == 0) return;
        using var change = Fx.ChangeTogether(placements[0].Target);
        foreach (var (target, kind) in placements)
            if (target is Permanent permanent)
                CountersService.Add(permanent, kind, 1, replacements, eventBus, putBy: putBy);
            else if (target is Player player)
                player.AddCounters(kind, 1, putBy);
    }
}

/// <summary>
/// An effect that is exactly "proliferate" (Karn's Bastion's {4}, {T};
/// Yawgmoth's {B}{B}, Discard a card; Evolution Sage's landfall), so a bot can
/// tell that activating it does something only when
/// <see cref="ProliferatePolicy"/> would choose something.
/// </summary>
public sealed class ProliferateEffect : Effect
{
    /// <param name="description">The effect's text.</param>
    /// <param name="fallbackController">The controller on the context-less
    /// legacy path (read when the effect resolves).</param>
    /// <param name="replacements">The game's replacement bus, when the card
    /// was built with it; otherwise the controller's.</param>
    /// <param name="eventBus">The game's event bus, when the card was built
    /// with it; otherwise the controller's.</param>
    public ProliferateEffect(
        string description,
        Func<Player?> fallbackController,
        ReplacementBus? replacements = null,
        IEventBus? eventBus = null)
        : base(description, async ctx =>
            await Proliferate.RunAsync(ctx, fallbackController(), replacements, eventBus))
    {
    }
}
