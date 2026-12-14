namespace Majik.Core.Rules.Sba.Checks;

/// <summary>
/// CR 704.5t — a venture marker is on the bottommost room of a dungeon and that dungeon isn't the
/// source of a room ability that has triggered but not yet left the stack: its owner completes it.
/// </summary>
public sealed class DungeonCompletedCheck : IStateBasedActionCheck
{
    public string Name => "DungeonCompleted";

    public ValueTask<bool> ExecuteAsync(SbaContext ctx) => ValueTask.FromResult(Execute(ctx));

    private static bool Execute(SbaContext ctx)
    {
        var anyExecuted = false;
        for (var i = 0; i < ctx.Players.Count; i++)
        {
            var player = ctx.Players[i];
            if (player.HasLost || player.Venture.Current is not { OnBottommostRoom: true } dungeon) continue;
            if (player.Game is not { } game || game.Services.Triggers.HasUnresolvedFrom(dungeon)) continue;

            var completed = game.CompleteDungeon(player, dungeon);
            if (ctx.EventBus is { } bus)
            {
                if (ctx.ZoneService is { } zones) zones.AfterTheseMoves(() => bus.Publish(completed));
                else bus.Publish(completed);
            }

            ctx.Report($"{player.Name} completed {dungeon.Definition.Name}");
            anyExecuted = true;
        }

        return anyExecuted;
    }
}
