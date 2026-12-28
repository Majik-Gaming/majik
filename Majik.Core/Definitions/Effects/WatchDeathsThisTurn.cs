using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Simulation;

namespace Majik.Core.Definitions;

/// <summary>"When[ever] [those objects] die[s] this turn, [instruction]" (CR 603.7b–e), made by the instruction that names them.
/// <para>It watches objects, not cards: one that left and came back is another (CR 400.7), and a change of controller or of
/// its types doesn't matter (CR 603.7c). Only a move from the battlefield to a graveyard counts (CR 700.4). Each such move
/// makes a firing of its own, also of two objects that die together, and that firing carries the object as it left, for the
/// instruction to read (CR 603.10a, 608.2h). Printed "when" or "whenever" makes no difference: the duration does (CR 603.7b).</para>
/// <para>Register it before the next state-based actions, so that objects which die from the same instruction count
/// (CR 704.3). The player who controlled that instruction controls it, whatever becomes of the source (CR 603.7d–e), and
/// it ends in the cleanup step (CR 514.2) or as that player leaves the game (CR 800.4d). A copy of the game rebuilds the watch
/// and the firings that wait.</para></summary>
public sealed record WatchDeathsThisTurn(EffectDef Instruction, bool SaysWhenever = true) : IDefinitionData
{
    public EffectDef Instruction { get; } = Instruction is { EventAmountNeeds: TriggerOffer.None, ContainsModalChoice: false }
        ? Instruction : throw new ArgumentException("A death watch takes an instruction without modes or an event amount.", nameof(Instruction));

    /// <param name="context">The resolution that names the objects.</param>
    /// <param name="watched">The objects.</param>
    /// <param name="words">What the line calls one of them, for the text of a firing on the stack.</param>
    internal void Register(EffectContext context, About watched, string words)
    {
        var resolution = context.Resolution;
        if (watched.Named.Count == 0 || !context.Controller.IsInGame || context.SourceCard is not { } source
            || ResolvingGame.Triggers(resolution, null) is not { } triggers) return;

        var operands = DelayedObjectOperands.Capture(resolution, source, watched) with { ExpiresAtCleanup = true };
        var created = Game.LogicalClockScope.Current.NextTimestamp();
        var program = new TriggerProgram.WatchedDeathsProgram(this, created, context.X,
            $"{source.Name}: {(SaysWhenever ? "Whenever" : "When")} {words} dies this turn");
        triggers.RegisterDelayed(program.Build(operands, context.Controller, identity: null));
    }

    internal string? SourceIn(DefinitionSourceWriter writer) => Instruction.SourceIn(writer) is { } body
        ? $"new WatchDeathsThisTurn({body}{(SaysWhenever ? "" : ", SaysWhenever: false")})" : null;
}
