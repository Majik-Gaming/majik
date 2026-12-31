namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 702.179f. “Your speed” on a resolving effect.</summary>
    public sealed record Speed : QuantityDef
    {
        internal const string Words = "your speed";

        internal override string CountValueWords => Words;
        internal override int Evaluate(EffectContext context) => context.Controller.Speed;
        internal override string SourceIn(CardText.DefinitionSourceWriter writer) => "new QuantityDef.Speed()";
    }
}
