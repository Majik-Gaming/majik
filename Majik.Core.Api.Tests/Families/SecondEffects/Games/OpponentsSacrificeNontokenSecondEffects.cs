using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class OpponentsSacrificeNontokenSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:modal-spell(one;spell-instruction~Each opponent sacrifices a nontoken artifact of their choice"
        + "|graveyard-return-spell~Return target artifact or creature card with mana value 2 or less from your graveyard to the battlefield"
        + "|spell-instruction~Creatures you control get +1/+1 and gain trample until end of turn)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("modal-spell", "operand/sacrifice", "opponents' nontoken permanents", ReadTime.Resolve),
            OpponentNontokenSacrificeInAGameTests.Lorehold, Citation, "spell.Effect.Modes[0].Effect",
            new EffectDef.OpponentsSacrificeNontoken(EffectDef.NontokenSacrificeKind.Artifact),
            typeof(OpponentNontokenSacrificeInAGameTests),
            nameof(OpponentNontokenSacrificeInAGameTests.LoreholdCharmAndItsCopySacrificeDistinctArtifactsThroughRestInPeace),
            [4], ["Darksteel Ingot", "Mind Stone", "Rest in Peace", ScenarioKit.SpellCopier]),
    ];
}
