using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Effects;

/// <summary>
/// CR 614.1d, 614.12 — a condition of "enters tapped unless …" held as data. The replacement asks it as the permanent
/// would enter, and a check of an installed replacement reads the same value
/// (<see cref="ConditionalEntersTappedReplacement.Condition"/>). It asks nobody: a choice is not a condition.
/// </summary>
public abstract record EntersUntappedCondition
{
    private protected EntersUntappedCondition() { }

    internal abstract bool Holds(Player controller, ICard card);
}

/// <summary>"… unless a player has <paramref name="Life"/> or less life." Any player still in the game, the
/// controller among them (CR 102.1, 800.4a).</summary>
public sealed record APlayerHasLifeAtMost(int Life) : EntersUntappedCondition
{
    internal override bool Holds(Player controller, ICard card)
    {
        if (controller.Game is not { } game) return Qualifies(controller);
        var players = game.Players;
        for (var seat = 0; seat < players.Count; seat++)
            if (Qualifies(players[seat])) return true;
        return false;
    }

    private bool Qualifies(Player player) => player.IsInGame && player.LifeTotal <= Life;
}

/// <summary>"… unless you control <paramref name="Count"/> or more basic lands." Counted as the permanent would
/// enter (CR 614.12), so a land entering at the same time is not there yet, and the entering one is never its own.
/// A basic land has the basic supertype; a basic land type does not give it (CR 205.4c, 305.6).</summary>
public sealed record YouControlAtLeastBasicLands(int Count) : EntersUntappedCondition
{
    internal override bool Holds(Player controller, ICard card)
    {
        var found = 0;
        foreach (var permanent in BattlefieldGroupGatherer.ControlledBy(controller))
            if (!ReferenceEquals(permanent, card) && BasicLand.Is(permanent) && ++found >= Count) return true;
        return false;
    }
}
