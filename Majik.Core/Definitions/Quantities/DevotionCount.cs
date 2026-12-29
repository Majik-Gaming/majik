using Majik.Core.CardText;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 700.5. The controller's devotion to a color at the time the amount is read.</summary>
    internal sealed record DevotionCount(ManaColor Color) : QuantityDef
    {
        internal override bool CanReadForPlayer => true;
        internal override int For(Player you) => Game.Devotion.To(you, Color);
        internal override int Evaluate(EffectContext context) => For(context.Controller);
        internal override string SourceCountWords => $"your devotion to {Color.ToString().ToLowerInvariant()}";
        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.ValueObjects", $"new QuantityDef.DevotionCount(ManaColor.{Color})");
    }
}
