using Majik.Core.Layers;

namespace Majik.Core.Definitions;

/// <summary>CR 118.7a, 601.2f, 602.2b: this ability costs generic mana less for each object counted.</summary>
public sealed record ActivationCostReduction : IDefinitionData
{
    public ActivationCostReduction(int genericEach, Quantity count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(genericEach);
        ArgumentNullException.ThrowIfNull(count);
        GenericEach = genericEach;
        Count = count;
    }

    public int GenericEach { get; }
    public Quantity Count { get; }
}
