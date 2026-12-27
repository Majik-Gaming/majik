using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Reveal through the first land, put it onto the battlefield tapped, and randomize the other revealed
    /// cards onto the bottom (CR 110.5b, 401.4, 608.2c, 609.3, 701.20a).</summary>
    public sealed record RevealFirstLandTapped : EffectDef
    {
        private static readonly RevealToMatch Instruction =
            new(RevealMatch.Land, RevealHitDestination.BattlefieldTapped, RevealRemainderDestination.RandomBottom);

        internal override BotIntent Intent => Instruction.Intent;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.RevealFirstLandTapped()";

        internal override ValueTask Resolve(EffectContext context) => Instruction.Resolve(context);
    }
}
