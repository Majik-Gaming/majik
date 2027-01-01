using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class PlayerSacrificesSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:modal-spell(one;spell-instruction~Each opponent sacrifices a nontoken artifact of their choice"
        + "|graveyard-return-spell~Return target artifact or creature card with mana value 2 or less from your graveyard to the battlefield"
        + "|spell-instruction~Creatures you control get +1/+1 and gain trample until end of turn)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("modal-spell", "operand/sacrifice", "named players' permanents", ReadTime.Resolve),
            PlayerSacrificesInAGameTests.Lorehold, Citation, "spell.Effect.Modes[0].Effect",
            new EffectDef.PlayerSacrifices(new Drawers.Each(DamagedPlayers.Opponents),
                !ObjectFilter.Token & ObjectFilter.Is(CardType.Artifact)),
            typeof(PlayerSacrificesInAGameTests),
            nameof(PlayerSacrificesInAGameTests.LoreholdCharmAndItsCopySacrificeDistinctArtifactsThroughRestInPeace),
            [4], ["Darksteel Ingot", "Mind Stone", "Rest in Peace", ScenarioKit.SpellCopier]),
    ];
}
