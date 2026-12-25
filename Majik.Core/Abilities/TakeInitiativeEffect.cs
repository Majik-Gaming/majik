namespace Majik.Core.Abilities;

/// <summary>
/// CR 109.5, 727.3, 727.5 — "you take the initiative": the controller of the resolving spell or
/// ability takes it, again when they already have it. <see cref="Game.Game.TakeInitiative"/> judges
/// what that does.
/// </summary>
internal sealed class TakeInitiativeEffect : IEffect
{
    private TakeInitiativeEffect()
    {
    }

    internal static TakeInitiativeEffect ForController { get; } = new();

    public string Description => "Take the initiative";

    public ValueTask ExecuteAsync(ResolutionContext context)
    {
        context.Controller.Game?.TakeInitiative(context.Controller);
        return ValueTask.CompletedTask;
    }
}
