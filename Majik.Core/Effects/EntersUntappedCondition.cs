using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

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

    // CR 102.2, 102.3, 800.4a — the players still in the game who are opponents of this one: not teammates.
    private protected static IEnumerable<Player> OpponentsOf(Player player) =>
        player.Game is { } game ? ContextOpponents.Of(game.Players, player) : [];
}

/// <summary>"… unless you have <paramref name="Count"/> or more opponents": it counts players, not permanents, so it
/// has no filter and no side (CR 102.2, 800.4a).</summary>
public sealed record OpponentsAtLeast(int Count) : EntersUntappedCondition
{
    internal override bool Holds(Player controller, ICard card) => OpponentsOf(controller).Take(Count).Count() >= Count;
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

    /// <summary>The opponents of that player still in the game, their permanents counted together
    /// (CR 102.2, 102.3, 800.4a).</summary>
    YourOpponents,
}

/// <summary>"… unless you control <paramref name="Count"/> or more basic lands", "… unless your opponents control
/// <paramref name="Count"/> or more lands": the permanents <paramref name="Filter"/> picks among those
/// <paramref name="Whose"/> names, <paramref name="Count"/> or more of them,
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
        if (Whose == CountedControl.You)
            found = CountUpTo(enough, controller, scope, card);
        else
            foreach (var opponent in OpponentsOf(controller))
                found += CountUpTo(enough - found, opponent, scope, card);
        return AtMost ? found <= Count : found >= Count;
    }

    // How many of one player's permanents the filter picks, stopping once the answer is known.
    private int CountUpTo(int enough, Player player, LiveScope scope, ICard entering)
    {
        var found = 0;
        // The zone's own list, by place: a land entering is a hot path, and this copies and allocates nothing.
        var cards = player.Zones.Battlefield.CardsView;
        for (var at = 0; at < cards.Count && found < enough; at++)
        {
            if (cards[at] is Permanent { IsPresentOnBattlefield: true } permanent && !ReferenceEquals(permanent, entering)
                && ReferenceEquals(permanent.Controller ?? player, player) && LiveDefinition.Matches(Filter, scope, permanent))
                found++;
        }

        return found;
    }
}
