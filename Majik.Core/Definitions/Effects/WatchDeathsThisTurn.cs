using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Simulation;

namespace Majik.Core.Definitions;

/// <summary>CR 603.7b–e, 700.4, 514.2. A delayed instruction for each death of a named object this turn.</summary>
public sealed record WatchDeathsThisTurn(EffectDef Instruction, bool SaysWhenever = true) : IDefinitionData
{
    public EffectDef Instruction { get; } = Instruction is { EventAmountNeeds: TriggerOffer.None, ContainsModalChoice: false }
        ? Instruction : throw new ArgumentException("A death watch takes an instruction without modes or an event amount.", nameof(Instruction));

    internal void Register(EffectContext context, About watched)
    {
        var resolution = context.Resolution;
        if (watched.Named.Count == 0 || !context.Controller.IsInGame || context.SourceCard is not { } source
            || ResolvingGame.Triggers(resolution, null) is not { } triggers) return;

        var operands = DelayedObjectOperands.Capture(resolution, source, watched) with { ExpiresAtCleanup = true };
        var created = Game.LogicalClockScope.Current.NextTimestamp();
        var program = new TriggerProgram.WatchedDeathsProgram(this, created, context.X);
        triggers.RegisterDelayed(program.Build(operands, context.Controller, identity: null));
    }

    internal string? SourceIn(DefinitionSourceWriter writer) => Instruction.SourceIn(writer) is { } body
        ? $"new WatchDeathsThisTurn({body}{(SaysWhenever ? "" : ", SaysWhenever: false")})" : null;
}
