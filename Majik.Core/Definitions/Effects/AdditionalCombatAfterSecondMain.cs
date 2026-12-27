using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Simulation;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 500.8, 505.1b, 603.7. Book a combat and main after the second main, and untap at that combat.</summary>
    internal sealed record AdditionalCombatAfterSecondMain(Affected UntapAtBeginning) : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            UntapAtBeginning.SourceIn(writer) is { } who ? $"new EffectDef.AdditionalCombatAfterSecondMain({who})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (context.SourceCard is { } source && ResolvingGame.Services(resolution) is { } services
                && services.Registries.AdditionalCombats.EnqueueAfterSecondMain() is { } grant)
            {
                var operands = DelayedObjectOperands.Capture(resolution, source, About.NoObject)
                    with { ExpiresAtCleanup = true };
                var program = new TriggerProgram.InsertedCombatUntapProgram(grant, UntapAtBeginning);
                services.Triggers.RegisterDelayed(program.Build(operands, context.Controller, identity: null));
            }
            return ValueTask.CompletedTask;
        }
    }
}
