using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class GroupFlashbackSecondEffects : ISecondEffectGames
{
    private const string Reader = InstructionSpellFamily.FamilyName;
    private const string Role = "operand/graveyard flashback grant";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("cost increase", ReadTime.Pay, nameof(GroupFlashbackInAGameTests.WholeCardPaysTaxesOnBothPrintedLines),
            [GroupFlashbackInAGameTests.Instant, GroupFlashbackInAGameTests.Tax]),
        Game("graveyard removal", ReadTime.Resolve, nameof(GroupFlashbackInAGameTests.RemovingTheGraveyardInResponseLeavesNothingToGrant),
            [GroupFlashbackInAGameTests.Instant, GroupFlashbackInAGameTests.Lantern]),
        Game("cast restriction", ReadTime.Offer, nameof(GroupFlashbackInAGameTests.ARestrictionStillBlocksUseOfTheGrant),
            [GroupFlashbackInAGameTests.Instant, GroupFlashbackInAGameTests.Restriction, "Twincast"]),
        Game("live provider", ReadTime.Expiry, nameof(GroupFlashbackInAGameTests.CleanupLeavesPrintedAndLiveFlashback),
            ["Think Twice", GroupFlashbackInAGameTests.Lier]),
    ];

    private static SecondEffectGame Game(string property, ReadTime time, string method, string[] helpers) =>
        new(new(Reader, Role, property, time), GroupFlashbackInAGameTests.Past,
            $"family:{Reader}({GroupFlashbackSpellGame.Partition};{GroupFlashbackSpellGame.Instruction})", "spell.Effect",
            new EffectDef.GrantGraveyardFlashback(), typeof(GroupFlashbackInAGameTests), method, [2], helpers);
}
