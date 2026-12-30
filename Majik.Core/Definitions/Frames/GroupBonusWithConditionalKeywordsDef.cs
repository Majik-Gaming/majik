using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 113.2c, 611.3a, 613.1f–g. One static ability changes the group's size and can also grant keywords
/// to that group while its source satisfies the additional condition.</summary>
internal sealed record GroupBonusWithConditionalKeywordsDef(ObjectFilter Members, int Power, int Toughness,
    ObjectFilter Guard, Seq<AbilityDef.Keyword> Keywords) : FrameDef
{
    private ContinuousEffectDef Size => ContinuousEffectDef.Of(Selector.Permanents(Members),
        new LayerPart.PtModify(PtFormula.Of(Power, Toughness)));

    private ContinuousEffectDef Grant => ContinuousEffectDef.Of(
        Selector.Permanents(new ObjectFilter.SourceMatches(Guard) & Members),
        new LayerPart.Abilities(AbilityChange.Add([.. Keywords])));

    internal override IEnumerable<AbilityDef.Static> EntryStatics => [new(Size), new(Grant)];

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, source =>
            [new DefinedStaticEffect(Size, Layer.PT_Modify, source), new DefinedStaticEffect(Grant, Layer.Abilities, source)],
            requireAbility: true);
}
