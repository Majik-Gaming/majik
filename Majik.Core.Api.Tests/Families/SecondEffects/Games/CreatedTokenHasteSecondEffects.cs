using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CreatedTokenHasteSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;Lieutenant — At the beginning of combat on your turn^ "
        + "if you control your commander^ create a 1/1 colorless Thopter artifact creature token with flying. That token gains haste until end of turn.)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("triggered", "operand/created token", "creation replacement", ReadTime.Resolve),
            NamedCreatureTokensInAGameTests.Apprentice, Citation, "ability[0].Effect",
            new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 1, 1, Seq<ManaColor>.Empty, Seq.Of(CardSubtype.Thopter), Seq.Of("Flying"))
            {
                ExtraTypes = Seq.Of(CardType.Artifact),
                GrantedHaste = new(CreatedTokenHasteReference.ThatToken, UntilEndOfTurn: true),
            },
            typeof(NamedCreatureTokensInAGameTests),
            nameof(NamedCreatureTokensInAGameTests.LieutenantGrantsTemporaryHasteToBothThoptersAfterTheSourceLeaves),
            [2], ["Doom Blade", NamedCreatureTokensInAGameTests.RedCommander]),
    ];
}
