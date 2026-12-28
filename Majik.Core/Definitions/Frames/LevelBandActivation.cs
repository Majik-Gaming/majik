using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>A level symbol grants its printed activation only within its inclusive counter range
/// (CR 711.2a–b). The ordinary layer-six grant tracks changes on this permanent.</summary>
public sealed record LevelBandActivation(PtEffects.Band Band, Seq<ActivatedAbilityDef> Activations) : FrameDef
{
    internal override IEnumerable<LinkDef> Reads => Activations.SelectMany(a => a.Reads);

    private ObjectFilter InBand => ObjectFilter.SourceHasCounters(CounterType.Level, Band.MinLevel, Band.MaxLevel);

    internal override IEnumerable<AbilityDef.Static> EntryStatics =>
        [new(PtEffects.LevelBandDefinition([Band])), .. Activations.Select(activation =>
            new AbilityDef.Static(AbilityEffects.GrantDefinition(Selector.SourceMatching(InBand), activation)))];

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, source =>
        [
            PtEffects.LevelBands(source, [Band]),
            .. Activations.Select(activation => AbilityEffects.HasWhile(source,
                InBand,
                new AbilityGrant(new GrantedAbility(activation, bearer => [activation.Bind(bearer, bearer.Controller!)]))
                {
                    IsUnderOwnSymbol = true,
                })),
        ]);
}
