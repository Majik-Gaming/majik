using Majik.Core.CardText;
using Majik.Core.Events;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The ability controller takes another turn immediately after this one (CR 500.7).</summary>
    internal sealed record TakeExtraTurn : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer) => "new EffectDef.TakeExtraTurn()";

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Controller is { HasLost: false, Game: { } game } player)
            {
                game.Services.ExtraTurns.EnqueueExtraTurn(player);
                game.Services.EventBus.Publish(new ExtraTurnAddedEvent(player));
            }
            return ValueTask.CompletedTask;
        }
    }
}
