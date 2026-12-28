using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Replaces the source's creature subtypes, sets its base power and toughness, and grants a keyword
    /// until cleanup (CR 205.1a, 400.7, 611.2c, 613.1d, 613.1f, 613.4b, 514.2).</summary>
    public sealed record BecomeCreatureForm(string PrintedReference, CardSubtype Subtype, int Power, int Toughness,
        string Keyword) : EffectDef
    {
        public CardSubtype Subtype { get; } = CreatureTypes.IsCreatureType(Subtype)
            ? Subtype : throw new ArgumentOutOfRangeException(nameof(Subtype));

        internal override string SelfWords => PrintedReference;

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.CurrentSource is not { IsPresentOnBattlefield: true, ActiveEffects: { } effects } source)
                return ValueTask.CompletedTask;

            using var change = Fx.ChangeTogether(effects);
            effects.Register(TypeEffects.CreatureForm(source, Subtype, Keyword));
            effects.Register(PtEffects.AnimatedBasePt(source, Power, Toughness));
            return ValueTask.CompletedTask;
        }

        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            writer.Namespaces.Add("Majik.Core.Cards.Types");
            return $"new EffectDef.BecomeCreatureForm({writer.Self(PrintedReference)}, CardSubtype.{Subtype}, "
                + $"{DefinitionLiterals.Number(Power)}, {DefinitionLiterals.Number(Toughness)}, {DefinitionLiterals.Literal(Keyword)})";
        }
    }
}
