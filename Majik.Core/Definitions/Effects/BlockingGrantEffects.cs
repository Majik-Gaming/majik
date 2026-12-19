using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 122.1. Put counters on the permanent selected by this instruction.</summary>
    public sealed record PutCounters(Affected Who, CounterType Counter, int Count) : EffectDef
    {
        internal override string? SelfWords => Who.SelfWords;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Who.SourceIn(writer) is { } who
            ? writer.Using("Majik.Core.Counters", $"new EffectDef.PutCounters({who}, "
                + $"{CardText.Families.PutCountersEffectFamily.SourceOf(Counter)}, {DefinitionLiterals.Number(Count)})")
            : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Cards.BotIntent Intent =>
            Counter == CounterType.MinusOneMinusOne ? Cards.BotIntent.Removal : Cards.BotIntent.Buff;

        // CR 122.1a, 122.1b: a +1/+1 or -1/-1 counter, or a keyword counter for a keyword worth having.
        public override RecipientChange? DescribeRecipientChange()
        {
            if (Count <= 0) return null;
            if (Counter == CounterType.MinusOneMinusOne) return new(Who, false, false);
            return Counter == CounterType.PlusOnePlusOne
                || Layers.CounterRules.Keyword(Counter) is { } keyword && GrantKeywords.IsGood(keyword)
                    ? new(Who, true, false) : null;
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            var group = Who.Resolve(context);
            using var change = Affecting.ChangeTogether(group);
            foreach (var target in group.OfType<Permanent>())
                CountersService.Add(target, Counter, Count, putBy: context.Controller);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>CR 205.1b, 400.7, 611.2a and 613.1d–g. Animate the same object through cleanup.
    /// RetainedType records an explicit retention sentence. The type change is additive, so it
    /// preserves all existing card types, supertypes and noncreature subtypes. ReplaceCreatureSubtypes is
    /// for "[creature types] artifact creature" only: any other wording keeps the creature types too.</summary>
    public sealed record AnimateSelf(int Power, int Toughness, Seq<CardSubtype> Subtypes, Seq<ManaColor> Colors,
        Seq<string> Keywords, Seq<CardType> AddedTypes, bool ReplaceCreatureSubtypes, CardType? RetainedType = null) : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.CurrentSource is not { Zone: Zones.ZoneType.Battlefield } source
                || source.ActiveEffects is not { } effects)
                return ValueTask.CompletedTask;

            using var change = Fx.ChangeTogether(effects);
            effects.Register(TypeEffects.Animation(source, Subtypes, Keywords,
                extraTypes: AddedTypes, replaceCreatureSubtypes: ReplaceCreatureSubtypes));
            if (Colors.Count != 0)
                effects.Register(ColorEffects.BecomesColors(source, Colors));
            effects.Register(PtEffects.AnimatedBasePt(source, Power, Toughness));
            return ValueTask.CompletedTask;
        }
    }
}
