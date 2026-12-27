using Majik.Core.Cards.Types;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

/// <summary>The card types an instruction counts among the cards it exiled from a graveyard.</summary>
public enum ExiledGraveyardFilter
{
    Any,
    Creature,
    ArtifactOrLand,
}

public abstract partial record QuantityDef
{
    /// <summary>For each matching card actually exiled by the enclosing instruction (CR 608.2h, 614.6).</summary>
    public sealed record ExiledGraveyardCount(ExiledGraveyardFilter Filter) : QuantityDef
    {
        internal bool Includes(uint types) => Filter switch
        {
            ExiledGraveyardFilter.Any => true,
            ExiledGraveyardFilter.Creature => (types & (1u << (int)CardType.Creature)) != 0,
            ExiledGraveyardFilter.ArtifactOrLand => (types & ((1u << (int)CardType.Artifact) | (1u << (int)CardType.Land))) != 0,
            _ => throw new ArgumentOutOfRangeException(nameof(Filter)),
        };

        internal override int Evaluate(EffectContext context)
        {
            var count = 0;
            foreach (var types in context.ExiledGraveyardTypes.Span)
                if (Includes(types)) count++;
            return count;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.ExiledGraveyardCount(ExiledGraveyardFilter.{Filter})";
    }
}
