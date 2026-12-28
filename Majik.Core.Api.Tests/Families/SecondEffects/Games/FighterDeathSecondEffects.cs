using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class FighterDeathSecondEffects : ISecondEffectGames
{
    private static readonly string Citation = "family:triggered(watched-event;Kal-if-fee — When ~ enters^ "
        + TargetedFightInstructionGame.FightAndWatch.Replace(',', '^') + ".)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("triggered", "operand/watched death", "object incarnation", ReadTime.Event),
            FighterDeathsInAGameTests.CardName, Citation, "ability[0].Effect.DeathWatch",
            new WatchDeathsThisTurn(new EffectDef.Draw(new QuantityDef.Fixed(1))), typeof(FighterDeathsInAGameTests),
            nameof(FighterDeathsInAGameTests.AWatchFollowsTheOriginalObjectForThisTurn), [4, "graveyard", 1], ["Grizzly Bears"]),
    ];
}
