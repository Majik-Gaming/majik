using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 111.3–4, 701.7a. One explicitly named legendary creature token with flying.</summary>
    public sealed record CreateNamedLegendaryFlyingToken(string Name, int Power, int Toughness, ManaColor Color, CardSubtype Subtype)
        : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer)
        {
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.ValueObjects"]);
            return $"new EffectDef.CreateNamedLegendaryFlyingToken({DefinitionLiterals.Literal(Name)}, "
                + $"{DefinitionLiterals.Number(Power)}, {DefinitionLiterals.Number(Toughness)}, ManaColor.{Color}, CardSubtype.{Subtype})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var token = new TokenFactory.TokenSpec(Power, Toughness, [Subtype], ["Flying"], [Color],
                Supertypes: [CardSupertype.Legendary], Named: Name);
            await TokenFactory.CreateOnBattlefieldAsync(token, context.Controller, 1, context.Resolution).ConfigureAwait(false);
        }
    }
}
