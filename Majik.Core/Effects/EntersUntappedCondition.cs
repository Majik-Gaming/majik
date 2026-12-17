using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;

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

/// <summary>Whose permanents <see cref="PermanentsControlled"/> counts.</summary>
public enum CountedControl
{
    /// <summary>The controller of the entering permanent (CR 109.5).</summary>
    You,
}

/// <summary>"… unless you control <paramref name="Count"/> or more basic lands": the permanents
/// <paramref name="Filter"/> picks among those <paramref name="Whose"/> names, <paramref name="Count"/> or more of them,
/// or with <paramref name="AtMost"/> that many or fewer. Each is read as it is now (CR 613), as the entering permanent
/// would enter (CR 614.12): one entering at the same time is not there yet, and the entering one is never counted.
/// A basic land has the basic supertype; a basic land type does not give it (CR 205.4c, 305.6).</summary>
public sealed record PermanentsControlled(CountedControl Whose, int Count, ObjectFilter Filter, bool AtMost = false)
    : EntersUntappedCondition
{
    internal override bool Holds(Player controller, ICard card)
    {
        var entering = card as Permanent;
        var scope = new LiveScope(entering, controller, entering?.ActiveEffects);
        var enough = AtMost ? Count + 1 : Count;
        var found = 0;
        foreach (var permanent in BattlefieldGroupGatherer.ControlledBy(controller))
        {
            if (found >= enough) break;
            if (!ReferenceEquals(permanent, card) && permanent is Card counted && LiveDefinition.Matches(Filter, scope, counted))
                found++;
        }

        return AtMost ? found <= Count : found >= Count;
    }
}
