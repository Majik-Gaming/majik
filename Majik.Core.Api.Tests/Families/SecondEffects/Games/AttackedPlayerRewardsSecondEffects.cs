using Majik.Core.Definitions;
using Majik.Core.Tokens;
using static Majik.Core.Api.Tests.Families.AttackedPlayerRewardsInAGameTests;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class AttackedPlayerRewardsSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;" + PlayerAuraInAGameTests.Head + "^ "
        + AttackedPlayerRewardsInstructionGame.Gold + AttackedPlayerRewardsInstructionGame.Repeat + ".)";

    private static readonly EffectDef.AttackedPlayerRewards Reward =
        new(new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Gold));

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("triggered", "subject/declaration", "enchanted player", ReadTime.Event),
            Opulence, Citation, "ability[0].When", new TriggerDef.PlayerAttacks { AgainstEnchantedPlayer = true },
            typeof(AttackedPlayerRewardsInAGameTests), nameof(AttackedPlayerRewardsInAGameTests.EachCreatorGetsItsOwnBatchInPrintedOrder),
            [Opulence, 4, false, true], ["Grizzly Bears"]),
        new(new("triggered", "operand/attacking opponents", "live direct attacks", ReadTime.Resolve),
            Opulence, Citation, "ability[0].Effect", Reward,
            typeof(AttackedPlayerRewardsInAGameTests), nameof(AttackedPlayerRewardsInAGameTests.OnlyAttackersStillAtThePlayerAreRewarded),
            ["redirect", false], ["Grizzly Bears", "Karn, the Great Creator"]),
        new(new("triggered", "operand/attacking opponents", "creator replacement", ReadTime.Resolve),
            Opulence, Citation, "ability[0].Effect", Reward,
            typeof(AttackedPlayerRewardsInAGameTests), nameof(AttackedPlayerRewardsInAGameTests.EachCreatorGetsItsOwnBatchInPrintedOrder),
            [Opulence, 4, false, true], ["Grizzly Bears"]),
    ];
}
