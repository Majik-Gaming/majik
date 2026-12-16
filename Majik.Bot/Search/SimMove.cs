using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;

namespace Majik.Bot.Search;

/// <summary>
/// One legal move at a decision point in a simulated game. Discriminated over
/// the three combat/priority decision shapes the search harness intercepts.
/// </summary>
public sealed class SimMove
{
    /// <summary>Stable edge label for MCTS tree keying.</summary>
    public string Key { get; }

    /// <summary>Non-null when this is a DeclareAttackers move.</summary>
    public CombatPlan? CombatPlan { get; }

    /// <summary>Non-null when this is a DeclareBlockers move.</summary>
    public BlockPlan? BlockPlan { get; }

    /// <summary>Non-null when this is a Priority move.</summary>
    public PriorityAction? PriorityAction { get; }

    /// <summary>For a priority move captured in a simulated game: which priority window of the
    /// searched seat it was offered in, counted from 1 since the seat's decision before it. The
    /// simulation is deterministic, so a replay of the same moves reaches the decision in the
    /// same window, and need not build the offer of every window to find it. Null when that is
    /// not known.</summary>
    internal int? Window { get; }

    /// <summary>True when this move declares no attackers (pass-attack).</summary>
    public bool IsEmptyAttack => CombatPlan is { } p && p.Attackers.Count == 0;

    /// <summary>
    /// True when this move declares the maximum number of eligible attackers
    /// (every eligible attacker attacks). Populated for attacker-subset moves.
    /// </summary>
    public bool IsAllOutAttack { get; }

    /// <summary>True when this is a priority-pass move.</summary>
    public bool IsPass => PriorityAction is PriorityAction.PassAction;

    private SimMove(string key, CombatPlan plan, bool isAllOut)
    {
        Key = key;
        CombatPlan = plan;
        IsAllOutAttack = isAllOut;
    }

    private SimMove(string key, BlockPlan plan)
    {
        Key = key;
        BlockPlan = plan;
    }

    private SimMove(string key, PriorityAction action, int? window)
    {
        Key = key;
        PriorityAction = action;
        Window = window;
    }

    /// <summary>This move for a replay that does not start where its window was counted from
    /// (a resume in the middle of a path).</summary>
    internal SimMove WithoutWindow() =>
        PriorityAction is { } action && Window is not null ? new SimMove(Key, action, window: null) : this;

    // ── Factory helpers ──────────────────────────────────────────────────────

    internal static SimMove FromCombatPlan(CombatPlan plan, int eligibleCount)
    {
        var key = plan.Attackers.Count == 0
            ? "Attack:{}"
            : $"Attack:{{{string.Join(",", plan.Attackers.Select(a => a.Attacker.Name))}}}";
        var isAllOut = plan.Attackers.Count == eligibleCount && eligibleCount > 0;
        return new SimMove(key, plan, isAllOut);
    }

    internal static SimMove FromBlockPlan(BlockPlan plan)
        => new(Majik.Bot.Combat.BlockCombatEval.PlanKey(plan), plan);

    // Use the destination game's permanent in both directions. A control effect can leave
    // it in another seat's battlefield list. The priority loop checks the payment again.
    internal static PriorityAction.TurnFaceUp? RebindTurnFaceUp(PriorityAction.TurnFaceUp up, GameContext ctx)
    {
        var permanent = ctx.AllPlayers.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .FirstOrDefault(p => p.InstanceId == up.Permanent.InstanceId && p.IsFaceDown
                && (p.Controller ?? p.Owner) == ctx.Self);
        return permanent is null ? null : up with { Permanent = permanent };
    }

    internal static PriorityAction? RebindActivation(PriorityAction action, GameContext ctx)
    {
        // Scripted search moves let the sandbox choose targets itself.
        var source = action switch
        {
            PriorityAction.ActivateAbility { Targets.Count: 0 } a => a.Ability.Source as ICard,
            PriorityAction.ActivateLoyaltyAbility { Targets.Count: 0 } l => l.Ability.Source,
            PriorityAction.ActivateManaAbility m => m.Source,
            _ => null,
        };
        if (source is null || FindActivationSource(ctx, source.InstanceId) is not { } copy) return null;

        // Use the same identifying keys as bot decision replay: a printed
        // activation id, or the ordinal within the loyalty or mana kind.
        return action switch
        {
            PriorityAction.ActivateAbility a when copy.Abilities.OfType<IActivatedAbility>()
                .FirstOrDefault(ability => ability.Id == a.Ability.Id) is { } activated => a with { Ability = activated },
            PriorityAction.ActivateLoyaltyAbility l when AtSamePosition(source, copy, l.Ability) is { } loyalty =>
                l with { Ability = loyalty },
            PriorityAction.ActivateManaAbility m when AtSamePosition(source, copy, m.Ability) is { } mana =>
                m with { Source = copy, Ability = mana },
            _ => null,
        };
    }

    private static ICard? FindActivationSource(GameContext ctx, Guid id)
    {
        foreach (var player in ctx.AllPlayers)
            if (Find(player.Zones.Battlefield.CardsView, id) is { } permanent) return permanent;

        var zones = ctx.Self.Zones;
        return Find(zones.Hand.CardsView, id) ?? Find(zones.Graveyard.CardsView, id)
            ?? Find(zones.Exile.CardsView, id) ?? Find(zones.Command.CardsView, id);

        static ICard? Find(IReadOnlyList<ICard> cards, Guid id)
        {
            for (var i = 0; i < cards.Count; i++)
                if (cards[i].InstanceId == id) return cards[i];
            return null;
        }
    }

    private static T? AtSamePosition<T>(ICard source, ICard copy, T ability) where T : class, IAbility
    {
        var index = 0;
        foreach (var candidate in source.Abilities)
        {
            if (ReferenceEquals(candidate, ability))
                return copy.Abilities.OfType<T>().ElementAtOrDefault(index);
            if (candidate is T) index++;
        }
        return null;
    }

    internal static SimMove FromPriorityAction(PriorityAction action, int? window = null)
    {
        var key = action switch
        {
            PriorityAction.PassAction => "Pass",
            PriorityAction.CastSpell cs => $"Cast:{cs.Card.Name}",
            PriorityAction.PlayLand pl => $"Land:{pl.Land.Name}",
            PriorityAction.ActivateAbility aa => $"Activate:{aa.Ability}",
            // The id, not the record: its text would print the face-down permanent.
            PriorityAction.TurnFaceUp up => $"TurnFaceUp:{up.Permanent.InstanceId}",
            _ => action.ToString() ?? "Unknown"
        };
        return new SimMove(key, action, window);
    }

    /// <summary>
    /// Creates a minimal SimMove with only a key set — for use in unit tests
    /// that exercise tree/MCTS logic without a real engine.
    /// </summary>
    internal static SimMove ForTest(string key) =>
        new SimMove(key, CombatPlan.None, isAllOut: false);
}
