using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The controller's modified creatures (CR 109.5, 700.9).</summary>
    internal sealed record ModifiedCreatures : QuantityDef
    {
        internal override string SourceCountWords => "the number of modified creatures you control";

        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override int For(Players.Player you) =>
            BattlefieldGroupGatherer.ControlledBy(you).OfType<Permanent>()
                .Count(card => CurrentCharacteristics.IsCreatureOnBattlefield(card) && CurrentCharacteristics.IsModified(card));

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.ModifiedCreatures()";
    }
}
