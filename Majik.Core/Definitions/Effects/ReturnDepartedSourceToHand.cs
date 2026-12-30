using Majik.Core.Cards;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Return the card that the source became when it left for a graveyard (CR 400.3, 400.7e, 603.6c).</summary>
    public sealed record ReturnDepartedSourceToHand : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new EffectDef.ReturnDepartedSourceToHand()";

        private static readonly ReturnFromGraveyard ReturnSource =
            new(new Affected.DepartedSource(), new ReturnTo.Hand());

        internal override ValueTask Resolve(EffectContext context) => ReturnSource.Resolve(context);
    }
}
