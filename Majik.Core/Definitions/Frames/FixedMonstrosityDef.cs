using Majik.Core.CardText;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

/// <summary>A printed mana-only activated ability whose instruction is a fixed monstrosity (CR 602, 701.37).</summary>
public sealed record FixedMonstrosityDef : FrameDef
{
    public FixedMonstrosityDef(string mana, int count)
    {
        Mana = mana;
        Count = count;
        Activation = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana(mana)), default,
            new EffectDef.Monstrosity(count), TimingDef.AnyTime);
    }

    public string Mana { get; }
    public int Count { get; }

    [DefinitionDerived("The constructor builds the activation from Mana and Count.")]
    internal ActivatedAbilityDef Activation { get; }

    internal override void Materialize(FrameBuildContext context) =>
        Activation.Materialize(context, $"{Mana}: Monstrosity {DefinitionLiterals.Number(Count)}.");
}
