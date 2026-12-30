using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"[Who] becomes a N/N [colors and creature types] creature [with keywords] until end of turn. It's still a
    /// land": another permanent becomes a creature and keeps every type, subtype and ability it has (CR 205.1b): the types
    /// in layer 4, the colors in layer 5, the keywords in layer 6 and the base power and toughness in layer 7b
    /// (CR 613.1d, 613.1e, 613.1f, 613.4b), until cleanup (CR 514.2). A permanent animating itself is
    /// <see cref="AnimateSelf"/>.</summary>
    public sealed record AnimatePermanent(Affected Who, int Power, int Toughness, Seq<CardSubtype> Subtypes,
        Seq<ManaColor> Colors, Seq<string> Keywords, bool SizeFromManaValue = false, bool UntilYourNextTurn = false) : EffectDef, IChangesAGroup
    {
        internal override string? SelfWords => Who.SelfWords;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override BotIntent Intent => BotIntent.Buff;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var subtypes = string.Join(", ", Subtypes.Select(subtype => $"CardSubtype.{subtype}"));
            var colors = string.Join(", ", Colors.Select(color => $"ManaColor.{color}"));
            var keywords = string.Join(", ", Keywords.Select(DefinitionLiterals.Literal));
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.ValueObjects"]);
            return $"new EffectDef.AnimatePermanent({who}, {DefinitionLiterals.Number(Power)}, "
                + $"{DefinitionLiterals.Number(Toughness)}, {(Subtypes.Count == 0 ? "default" : $"Seq.Of({subtypes})")}, "
                + $"{(Colors.Count == 0 ? "default" : $"Seq.Of({colors})")}, "
                + $"{(Keywords.Count == 0 ? "default" : $"Seq.Of({keywords})")}"
                + (SizeFromManaValue ? ", SizeFromManaValue: true" : "")
                + (UntilYourNextTurn ? ", UntilYourNextTurn: true" : "") + ")";
        }

        internal override ValueTask Resolve(EffectContext context) => Change(context, Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(context, group);

        private ValueTask Change(EffectContext context, IReadOnlyList<object> group)
        {
            using var change = Affecting.ChangeTogether(group);
            foreach (var affected in group)
            {
                if (Affecting.Permanent(affected, Who) is not { } permanent) continue;
                var effects = permanent.ActiveEffects!;
                var manaValue = SizeFromManaValue ? permanent.GetEffectiveManaValue() : 0;
                Register(TypeEffects.Animation(permanent, Subtypes, Keywords, untilEndOfTurn: !UntilYourNextTurn));
                if (Colors.Count != 0) Register(ColorEffects.BecomesColors(permanent, Colors));
                Register(PtEffects.AnimatedBasePt(permanent, SizeFromManaValue ? manaValue : Power,
                    SizeFromManaValue ? manaValue : Toughness, untilEndOfTurn: !UntilYourNextTurn));

                void Register(ContinuousEffect effect) =>
                    effects.Register(UntilYourNextTurn ? effect.UntilNextTurnOf(context.Controller) : effect);
            }
            return ValueTask.CompletedTask;
        }
    }
}
