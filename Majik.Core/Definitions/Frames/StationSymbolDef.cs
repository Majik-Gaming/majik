using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>The power and toughness box beside a station symbol: the permanent is a creature with this base power and
/// toughness while the symbol's condition holds (CR 722.2b).</summary>
public sealed record StationCreature(int Power, int Toughness) : IDefinitionData;

/// <summary>
/// A station symbol and what is printed under it (CR 722.2): while the permanent has <paramref name="Counters"/> or
/// more charge counters it has <paramref name="Abilities"/>, and with a <paramref name="Creature"/> box it is also a
/// creature. The abilities are granted on the mechanism of max speed (<see cref="AbilityCondition"/>).
/// </summary>
public sealed record StationSymbolDef(int Counters, Seq<AbilityDef> Abilities, StationCreature? Creature = null) : FrameDef
{
    internal override IEnumerable<LinkDef> Reads => Abilities.OfType<FrameDef>().SelectMany(frame => frame.Reads);

    internal override void Materialize(FrameBuildContext context)
    {
        var (definition, printed) = context.Face
            ?? throw new InvalidOperationException($"{context.Card.Name}: a station symbol needs its face.");
        // CR 722.2b, 613.6: one effect starting in layer 4 that adds the type and sets base power and toughness in 7b.
        // Its ability is asked of the shown face, so it goes on when the ability is removed in layer 6.
        if (Creature is { } creature)
        {
            var effect = ContinuousEffectDef.Of(
                Selector.SourceMatching(ObjectFilter.SourceHasCounters(CounterType.Charge, Counters)),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
                new LayerPart.PtSet(PtFormula.Of(creature.Power, creature.Toughness)));
            context.WhileOnBattlefield(this, source => [new DefinedStaticEffect(effect, Layer.Type, source)],
                requireAbility: true, marker: new StationCreatureMarker(Counters, creature.Power, effect));
        }

        context.Under(AbilityCondition.ChargeCounters(Counters, Creature is not null), () =>
            DefinitionBuild.MaterializeEach(definition, printed, Abilities, context, context.Owner, markers: true));
    }
}

/// <summary>The static ability of a creature symbol on the permanent that has it, with what a bot reads of it. Its effect is
/// registered only on the battlefield, so an entry with charge counters reads it here (CR 614.12, 722.2b).</summary>
internal sealed class StationCreatureMarker(int counters, int power, ContinuousEffectDef effect) : FrameBuildContext.StaticAbility
{
    internal ContinuousEffectDef Effect { get; } = effect;
    internal int Counters { get; } = counters;
    internal int Power { get; } = power;
}
