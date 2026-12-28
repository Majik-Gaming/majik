using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ExileThenCopySecondEffects : ISecondEffectGames
{
    private const string Citation = "family:spell-instruction(exile-then-copy;exile target nonland permanent. "
        + "Each player other than its controller creates a token that's a copy of it)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Case("last controller", nameof(CopiesForOtherPlayersInAGameTests.EachPlayerExceptTheLastControllerCreatesACopy), ["Grizzly Bears"], [4]),
        Case("zone replacement", nameof(CopiesForOtherPlayersInAGameTests.ARedirectedExileStillCopiesTheOriginalAndOnlyOneCreatorDoubles),
            ["Isamaru, Hound of Konda", "Doubling Season", "Unholy Strength"]),
        Case("spell copy", nameof(CopiesForOtherPlayersInAGameTests.TheCopiedSpellExilesOnlyOnce), ["Reverberate", "Serra Angel"]),
    ];

    private static SecondEffectGame Case(string property, string method, string[] helpers, object[]? row = null) =>
        new(new("spell-instruction", "operand/copied permanent", property, ReadTime.Resolve), "Fractured Identity",
            Citation, "spell.Effect",
            new EffectDef.ExileThenCopy(new EffectDef.Exile(new Affected.Target(0)),
                new EffectDef.CreateTokenCopies(new CopiedObject.Target(0), new QuantityDef.Fixed(1))
                {
                    Creator = new(CopyCreatorKind.EachExceptOriginalController),
                }),
            typeof(CopiesForOtherPlayersInAGameTests), method, row ?? [], helpers);
}
