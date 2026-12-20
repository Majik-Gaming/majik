using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 305.2, 305.3. The controller may make one more land play this turn using the usual timing.</summary>
    public sealed record AdditionalLandPlayThisTurn : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Ramp;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.AdditionalLandPlayThisTurn()";

        internal override ValueTask Resolve(EffectContext context)
        {
            var player = ResolvingGame.PlayerFor(context.Resolution, context.Controller);
            player.Game?.Services.LandDrops.GrantAdditionalPlayThisTurn(player);
            return ValueTask.CompletedTask;
        }
    }
}
