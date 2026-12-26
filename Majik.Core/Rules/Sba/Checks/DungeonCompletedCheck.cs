namespace Majik.Core.Rules.Sba.Checks;

/// <summary>
/// CR 704.5t — a venture marker is on the bottommost room of a dungeon and that dungeon isn't the
/// source of a room ability that has triggered but not yet left the stack: its owner completes it.
/// </summary>
public sealed class DungeonCompletedCheck : IStateBasedActionCheck
{
    public string Name => "DungeonCompleted";

    public void Find(SbaContext ctx)
    {
        foreach (var player in ctx.Players)
        {
            if (player.HasLost || player.Venture.Current is not { OnBottommostRoom: true } dungeon) continue;
            if (player.Game is { } game && !game.Services.Triggers.HasUnresolvedFrom(dungeon))
                ctx.Add(new CompleteDungeon(player, dungeon));
        }
    }
}
