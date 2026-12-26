using Majik.Core.Abilities;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;

namespace Majik.Bot.Tests.Invariants;

/// <summary>
/// CR 305.2 — a player plays no more lands in a turn than they are
/// allowed, only in their own main phase with the stack empty, and every land
/// play counts. The plays are counted here, from what the seats did, not read
/// from the engine's counter.
/// </summary>
public sealed class LandPlayInvariant : IInvariant
{
    private readonly Dictionary<(Player, int), int> _played = new();

    public string Rule => "305.2";
    public string Description => "Land plays stay within the turn's allowance";
    public CheckPoint When => CheckPoint.All;

    public IEnumerable<Finding> Check(InvariantContext game)
    {
        if (game.CompletedAction is not { PlayedALand: true } play) yield break;
        var key = (play.Actor, play.Turn);
        var before = _played.GetValueOrDefault(key);
        _played[key] = before + 1;
        var subject = $"{play.Actor.Name}:{play.Turn}:{before}";
        var what = $"{play.Actor.Name} played {play.Card?.Name} in {play.Step}";

        if (before + 1 > play.LandPlaysAllowed)
            yield return new("over-allowance", subject, $"{what}: land play {before + 1} of {play.LandPlaysAllowed}");
        if (!play.OwnTurn || play.Step is not (StepStateType.PreCombatMain or StepStateType.PostCombatMain) || !play.StackWasEmpty)
            yield return new("outside-own-main-phase", subject, $"{what} (own turn {play.OwnTurn}, stack empty {play.StackWasEmpty})");
        // The engine's counter did not move for an earlier play this turn.
        if (play.LandPlaysCounted < before)
            yield return new("play-not-counted", subject, $"{what}: the engine counted {play.LandPlaysCounted} of {before} earlier land plays");
    }
}

/// <summary>
/// CR 601.2 / 602.2 — an action taken from what the engine offered is carried
/// out: it is never reversed (CR 734.1) and never silently dropped.
/// </summary>
public sealed class OfferedIsExecutableInvariant : IInvariant
{
    private int _count;

    public string Rule => "601.2";
    public string Description => "An offered action is never reversed";
    public CheckPoint When => CheckPoint.All;

    public IEnumerable<Finding> Check(InvariantContext game)
    {
        if (game.CompletedAction is not { } taken) yield break;
        if (taken.Reversals.Count == 0 && taken.Happened) yield break;
        var kind = taken.Action switch
        {
            PriorityAction.PlayLand => "land",
            PriorityAction.CastSpell c => c.AlternativeCost is { } alt ? $"cast:{alt.GetType().Name}" : "cast",
            PriorityAction.ActivateAbility => "activate",
            PriorityAction.ActivateLoyaltyAbility => "loyalty",
            PriorityAction.ActivateManaAbility => "mana",
            _ => taken.Action.GetType().Name,
        };
        var why = taken.Reversals.Count > 0 ? string.Join(" / ", taken.Reversals) : "nothing happened and no reason was given";
        yield return new($"{kind}|{taken.Card?.Name ?? "?"}", $"{_count++}",
            $"{(taken.ByChaos ? "chaos" : "bot")} seat {taken.Actor.Name} chose it at turn {taken.Turn} {taken.Step}: {why}")
        {
            // Dropped without a reason while the seat had mana it could only get by sacrificing another
            // permanent: the bot does not pay with that.
            Circumstance = taken.Reversals.Count == 0 && game.Battlefield().Any(p =>
                ReferenceEquals(p.Controller, taken.Actor)
                && EffectiveManaAbilities.For(p, game.Services.Effects).Any(SacrificesAnotherPermanent))
                    ? SacrificeForMana : null,
        };
    }

    /// <summary>The circumstance of https://github.com/users/bg9m9r/projects/4?pane=issue&amp;itemId=348993866.</summary>
    public const string SacrificeForMana = "a mana ability sacrifices another permanent";

    private static bool SacrificesAnotherPermanent(IManaAbility ability) =>
        ability is ManaAbility { CostSacrificesOrDiscards: true, CostSacrificesOnlyItsSource: false };
}

/// <summary>
/// CR 734.1 — a cast or activation that cannot be completed is reversed: the game returns to
/// the state before it, apart from what the engine says it could not take back.
/// </summary>
public sealed class ReversedProposalInvariant : IInvariant
{
    public string Rule => "734.1";
    public string Description => "after a refused cast or activation the state is the state before it";
    public CheckPoint When => CheckPoint.Priority;

    public IEnumerable<Finding> Check(InvariantContext game)
    {
        if (game.CompletedAction is not { StateBefore: { } before, StateAfterReversal: { } after } taken
            || taken.Kept.Count > 0 || after == before) yield break;
        var oldLines = before.Split('\n');
        var newLines = after.Split('\n');
        var differences = oldLines.Except(newLines).Select(line => $"- {line.Trim()}")
            .Concat(newLines.Except(oldLines).Select(line => $"+ {line.Trim()}"));
        var kind = taken.Action is PriorityAction.CastSpell ? "cast" : "activation";
        yield return new Finding($"refused {kind} left a change", $"{taken.Card?.InstanceId} turn {taken.Turn}",
            $"{taken.Card?.Name}: {string.Join(" / ", differences)}");
    }
}

/// <summary>
/// CR 602.2, 605.3a — an ability that went on the stack, or a mana ability that was activated, was activated
/// by the player who might activate it as the activation began. Control may change while the costs are paid
/// (CR 601.6).
/// </summary>
public sealed class ActivationPermissionInvariant : IInvariant
{
    public string Rule => "602.2";
    public string Description => "A stacked activation began with its source's allowed activator";
    public CheckPoint When => CheckPoint.Priority;

    public IEnumerable<Finding> Check(InvariantContext game)
    {
        if (game.CompletedAction is not { Announced: true, Card: { } source } taken
            || taken.Action is not (PriorityAction.ActivateAbility or PriorityAction.ActivateLoyaltyAbility
                or PriorityAction.ActivateManaAbility)
            || ReferenceEquals(taken.Actor, taken.ActivatorBefore)) yield break;

        yield return new("activation without permission", $"{source.InstanceId} turn {taken.Turn}",
            $"{taken.Actor.Name} activated {source.Name}, whose allowed activator was {taken.ActivatorBefore?.Name}");
    }
}

/// <summary>The invariants a game is checked against.</summary>
public static class InvariantCatalog
{
    /// <summary>A fresh set for one game.</summary>
    public static IReadOnlyList<IInvariant> ForOneGame() => new IInvariant[]
    {
        new CardZoneInvariant(),
        new CommanderInvariant(),
        new DepartedPlayerInvariant(),
        new CommanderLeftBehindInvariant(),
        new PendingStateBasedActionInvariant(),
        new PendingTriggerInvariant(),
        new PermanentStatusInvariant(),
        new CombatStateInvariant(),
        new ManaPoolEmptiesInvariant(),
        new ManaUnitSourceInvariant(),
        new StackEmptyAtStepEndInvariant(),
        new LandPlayInvariant(),
        new OfferedIsExecutableInvariant(),
        new ActivationPermissionInvariant(),
        new ReversedProposalInvariant(),
        new ReversedDeclarationInvariant(),
    };
}
