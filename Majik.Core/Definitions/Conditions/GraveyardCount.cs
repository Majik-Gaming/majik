using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    public enum GraveyardWording { There, Contracted, YouHave }

    /// <summary>A comparison of a graveyard quantity at the moment it is asked (CR 109.5, 207.2c, 603.4, 611.3a).</summary>
    public sealed record GraveyardCount(Quantity Measure, CountComparison Comparison, int Count,
        GraveyardWording Wording = GraveyardWording.There, bool AndOr = false) : ConditionDef
    {
        internal override bool AsksOnlyPlayers => true;

        internal override ObjectFilter AsFilter() => new ObjectFilter.GraveyardQuantity(this);

        internal bool Meets(in LiveScope scope) =>
            scope.You is not null && Matches(LiveDefinition.EvaluateInPass(Measure, scope));

        internal override bool Holds(EffectContext context) => Meets(context.Scope);

        internal bool Matches(int current) => CompareCount(Comparison, Count, current);

        internal string? SourceIn(DefinitionSourceWriter writer) =>
            QuantitySource.Write(Measure, writer) is { } measure
                ? writer.Using("Majik.Core.Layers", $"new ConditionDef.GraveyardCount({measure}, ConditionDef.CountComparison.{Comparison}, "
                    + DefinitionLiterals.Number(Count)
                    + (Wording != GraveyardWording.There ? $", ConditionDef.GraveyardWording.{Wording}" : "")
                    + (AndOr ? ", AndOr: true)" : ")"))
                : null;
    }
}
