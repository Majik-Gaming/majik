using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>CR 109.5, 608.2b, 726.3 — a player becomes the monarch as this instruction resolves.</summary>
internal sealed class BecomeMonarchEffect : IEffect
{
    private enum Operand { Controller, LegalTarget, EventPlayer }

    private readonly Operand _operand;
    private readonly int _slot;

    private BecomeMonarchEffect(Operand operand, int slot = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        _operand = operand;
        _slot = slot;
    }

    internal static BecomeMonarchEffect ForController { get; } = new(Operand.Controller);
    internal static BecomeMonarchEffect ForEventPlayer { get; } = new(Operand.EventPlayer);

    /// <summary>The slot for a single target player, or the player's index in a spell's flat targets.</summary>
    internal static BecomeMonarchEffect ForTarget(int slot = 0) => new(Operand.LegalTarget, slot);

    public string Description => "Become the monarch";

    public ValueTask ExecuteAsync(ResolutionContext context)
    {
        var player = _operand switch
        {
            Operand.Controller => context.Controller,
            Operand.LegalTarget => GetLegalPlayerTarget(context),
            Operand.EventPlayer => context.TriggeringPlayer,
            _ => throw new InvalidOperationException("Unknown monarch operand."),
        };

        if (player is not null) context.Controller?.Game?.BecomeMonarch(player);
        return ValueTask.CompletedTask;
    }

    private Player? GetLegalPlayerTarget(ResolutionContext context)
    {
        if (context.SourceCard is not null)
            return context.ChosenTargets.Count > 0 && _slot < context.ChosenTargets[0].Count
                ? context.ChosenTargets[0][_slot] as Player
                : null;

        return _slot < context.ChosenTargets.Count && context.ChosenTargets[_slot].Count == 1
            ? context.ChosenTargets[_slot][0] as Player
            : null;
    }
}
