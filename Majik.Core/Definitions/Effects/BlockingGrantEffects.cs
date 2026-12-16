using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 122.1. Put counters on the permanent selected by this instruction.</summary>
    public sealed record PutCounters(Affected Who, CounterType Counter, int Count) : EffectDef
    {
        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Cards.BotIntent Intent =>
            Counter == CounterType.MinusOneMinusOne ? Cards.BotIntent.Removal : Cards.BotIntent.Buff;

        internal override ValueTask Resolve(EffectContext context)
        {
            var group = Who.Resolve(context);
            using var change = Affecting.ChangeTogether(group);
            foreach (var target in group.OfType<Permanent>())
                CountersService.Add(target, Counter, Count);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>CR 400.7, 611.2a and 613.1d–g. Animate the same object through cleanup.</summary>
    public sealed record AnimateSelf(int Power, int Toughness, Seq<CardSubtype> Subtypes, Seq<ManaColor> Colors,
        Seq<string> Keywords, bool ReplaceCreatureSubtypes) : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.CurrentSource is not { Zone: Zones.ZoneType.Battlefield } source
                || source.ActiveEffects is not { } effects)
                return ValueTask.CompletedTask;

            using var change = Fx.ChangeTogether(effects);
            Register(source, effects);
            return ValueTask.CompletedTask;
        }

        internal void Register(Permanent source, ContinuousEffectsService effects)
        {
            effects.Register(TypeEffects.Animation(source, Subtypes, Keywords,
                extraTypes: [CardType.Artifact], replaceCreatureSubtypes: ReplaceCreatureSubtypes));
            if (Colors.Count != 0)
                effects.Register(ColorEffects.BecomesColors(source, Colors));
            effects.Register(PtEffects.AnimatedBasePt(source, Power, Toughness));
        }
    }
}
