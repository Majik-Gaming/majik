using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>Both stars equal the number of permanents of a type and subtype you control (CR 208.2a, 604.3).</summary>
public sealed record ControlledSubtypePowerToughnessDef(CardType Type, CardSubtype Subtype) : FrameDef
{
    internal override bool DefinesPowerToughness => true;

    internal override void Materialize(FrameBuildContext context) => context.DefinePowerToughness(Bind);

    internal CharacteristicPowerToughness Bind()
    {
        var number = new Quantity.CountOf(Selector.Permanents(
            ObjectFilter.YouControl & ObjectFilter.Is(Type) & ObjectFilter.Is(Subtype)));
        return CharacteristicPowerToughness.Each(context => context.Read(number)) with { SourceIndependentCount = number };
    }
}
