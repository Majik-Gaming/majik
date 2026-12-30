using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>A level symbol sets base power and toughness and grants its printed abilities within its inclusive
/// counter range (CR 711.2a–b, 613.4b, 613.6).</summary>
public sealed record LevelBandActivation(PtEffects.Band Band, Seq<AbilityDef> Abilities) : FrameDef
{
    internal override IEnumerable<LinkDef> Reads => Abilities.OfType<FrameDef>().SelectMany(ability => ability.Reads);

    internal ObjectFilter InBand => ObjectFilter.SourceHasCounters(CounterType.Level, Band.MinLevel, Band.MaxLevel);

    internal string Label => Band.MaxLevel == int.MaxValue ? $"LEVEL {Band.MinLevel}+"
        : $"LEVEL {Band.MinLevel}-{Band.MaxLevel}";

    internal bool Holds(Permanent source)
    {
        var count = source.Counters.Count(CounterType.Level);
        return count >= Band.MinLevel && count <= Band.MaxLevel;
    }

    internal override IEnumerable<AbilityDef.Static> EntryStatics =>
        [EntryStaticAbilities.Conditional(InBand, Abilities, size: PtFormula.Of(Band.Power, Band.Toughness))];

    internal override void Materialize(FrameBuildContext context)
    {
        var face = context.Face;
        if (Abilities.Count > 0 && face is null)
            throw new InvalidOperationException($"{context.Card.Name}: a level symbol with abilities needs its face.");
        var size = PtEffects.LevelBandDefinition([Band]);
        // The conditional children supply the layer-six ability objects. Mark the size effect's layer-six part so the
        // layer pass selects its recipient there and carries it through to layer 7b (CR 613.6).
        if (Abilities.Count > 0)
            size = new(size.Affects, [new LayerPart.Abilities(AbilityChange.Add([])), .. size.Parts], size.Duration);
        context.WhileOnBattlefield(this, source => [new DefinedStaticEffect(size, Layer.PT_SetBase, source)],
            requireAbility: true);

        if (Abilities.Count > 0 && face is { } printedFace)
            context.Under(AbilityCondition.LevelCounters(this), () =>
                DefinitionBuild.MaterializeEach(printedFace.Definition, printedFace.Printed, Abilities, context,
                    context.Owner, markers: true));
    }
}
