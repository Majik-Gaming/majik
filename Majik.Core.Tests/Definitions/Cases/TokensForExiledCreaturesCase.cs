using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TokensForExiledCreaturesCase : RecordCase<EffectDef.TokensForExiledCreatures>
{
    protected override EffectDef.TokensForExiledCreatures Make() => new(
        new EffectDef.Exile(new Affected.Target(0, Distributive: true)),
        new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 2, 2, ManaColor.Green, Seq.Of(CardSubtype.Boar), default));

    internal override IEnumerable<object> Different()
    {
        var effect = Make();
        return
        [
            effect with { ExileStep = new EffectDef.Exile(new Affected.Target(1, Distributive: true)) },
            effect with { Token = effect.Token with { Power = 3 } },
        ];
    }
}
