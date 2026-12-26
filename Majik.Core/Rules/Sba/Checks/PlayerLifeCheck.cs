namespace Majik.Core.Rules.Sba.Checks;

/// <summary>CR 704.5a/b/c — a player with 0 life, an attempted empty-library
/// draw, or 10+ poison counters loses the game.</summary>
public sealed class PlayerLifeCheck : IStateBasedActionCheck
{
    public string Name => "PlayerLife";

    public void Find(SbaContext ctx)
    {
        foreach (var player in ctx.Players)
        {
            if (player.HasLost) continue;
            var causes = LossCause.None;
            if (player.LifeTotal <= 0) causes |= LossCause.Life;
            if (player.TriedToDrawFromEmptyLibrary) causes |= LossCause.Draw;
            if (player.PoisonCounters >= Majik.Core.Players.Player.LethalPoisonCounters) causes |= LossCause.Poison;
            if (causes != LossCause.None) ctx.Add(new LoseSeat(player, causes));
        }
    }
}
