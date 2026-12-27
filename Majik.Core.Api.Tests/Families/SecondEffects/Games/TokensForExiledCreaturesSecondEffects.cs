using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class TokensForExiledCreaturesSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:spell-instruction(tokens-for-exiled-creatures;exile X target creatures. "
        + "For each creature exiled this way%2C its controller creates a 2/2 green Boar creature token)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Case("operand/committed exile", "zone replacement",
            nameof(TokensForExiledCreaturesInAGameTests.OnlyCommittedExilesPayTheirLastControllers), ["Grizzly Bears", "Ornithopter"]),
        Case("operand/committed exile", "last controller",
            nameof(TokensForExiledCreaturesInAGameTests.OnlyCommittedExilesPayTheirLastControllers), ["Darksteel Myr"]),
        Case("operand/committed exile", "was a creature",
            nameof(TokensForExiledCreaturesInAGameTests.WhetherItWasACreatureIsReadAtDeparture), ["Ornithopter"]),
        Case("operand/committed exile", "spell copy",
            nameof(TokensForExiledCreaturesInAGameTests.ACopyPaysOnlyForItsOwnTargets), ["Twincast", "Serra Angel"], [false]),
        Case("operand/exile token creator", "departed player",
            nameof(TokensForExiledCreaturesInAGameTests.ACreatorCanLeaveDuringTheReplacementChoice), ["Grizzly Bears", "Ornithopter"]),
    ];

    private static SecondEffectGame Case(string role, string property, string method, string[] helpers, object[]? row = null) =>
        new(new("spell-instruction", role, property, ReadTime.Resolve), TokensForExiledCreaturesInAGameTests.Name,
            Citation, "spell.Effect",
            new EffectDef.TokensForExiledCreatures(new EffectDef.Exile(new Affected.Target(0, Distributive: true)),
                new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 2, 2, ManaColor.Green, Seq.Of(CardSubtype.Boar), default)),
            typeof(TokensForExiledCreaturesInAGameTests), method, row ?? [], helpers);
}
