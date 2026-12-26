using Majik.Core.Game;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>
/// CR 704.6c / 903.10a — in a Commander game, a player who has been dealt 21 or
/// more combat damage by the same commander over the course of the game loses
/// the game. The game counts the damage per commander card and player
/// (<see cref="CommanderState"/>) as it is dealt; this state-based action turns
/// the total into the loss, as <see cref="PlayerLifeCheck"/> does for CR 704.5a.
/// A game without commanders counts nothing, so nobody loses here.
/// </summary>
public sealed class CommanderDamageCheck : IStateBasedActionCheck
{
    public string Name => "CommanderDamage";

    public void Find(SbaContext ctx)
    {
        foreach (var player in ctx.Players)
            if (!player.HasLost && player.Game?.Commanders.HasTakenLethalCombatDamage(player) == true)
                ctx.Add(new LoseSeat(player, LossCause.CommanderDamage));
    }
}
