using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>CR 701.49 — a player ventures into the dungeon, or into Undercity
/// (CR 701.49d). <see cref="Game.Game.VentureAsync"/> judges what that does.</summary>
internal sealed class VentureEffect : IEffect
{
    private enum Operand { Controller, EventPlayer }

    private readonly Operand _operand;
    private readonly VentureQuality _quality;

    private VentureEffect(Operand operand, VentureQuality quality)
    {
        _operand = operand;
        _quality = quality;
    }

    internal static VentureEffect ForController(VentureQuality quality) => new(Operand.Controller, quality);

    /// <summary>"That player ventures into …".</summary>
    internal static VentureEffect ForEventPlayer(VentureQuality quality) => new(Operand.EventPlayer, quality);

    public string Description =>
        _quality == VentureQuality.Undercity ? "Venture into Undercity" : "Venture into the dungeon";

    public async ValueTask ExecuteAsync(ResolutionContext context)
    {
        var player = _operand == Operand.Controller ? context.Controller : context.TriggeringPlayer;
        if (player is not null && context.Controller.Game is { } game)
            await game.VentureAsync(player, _quality, context.Ct).ConfigureAwait(false);
    }
}
