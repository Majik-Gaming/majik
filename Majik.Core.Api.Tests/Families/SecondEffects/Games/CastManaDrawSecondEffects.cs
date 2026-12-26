using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CastManaDrawSecondEffects : ISecondEffectGames
{
    private const string Reader = InstructionSpellFamily.FamilyName;
    private const string Slot = "spell.Effect.Steps[0].Count";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("locked price", nameof(CastManaDrawInAGameTests.ANewColorPaidForATaxCounts),
            [CastManaDrawSpellGame.Truths, 4, "BGUR", 4], CastManaDrawInAGameTests.Tax),
        Game("copy", nameof(CastManaDrawInAGameTests.AStackCopyDrawsNothingButTheOriginalStillDraws),
            [], ScenarioKit.SpellCopier),
    ];

    private static SecondEffectGame Game(string property, string method, object[] row, string helper) =>
        new(new(Reader, "operand/cast payment", property, ReadTime.Resolve), CastManaDrawSpellGame.Truths,
            $"family:{Reader}({CastManaDrawSpellGame.Partition};{CastManaDrawSpellGame.Words.Replace(",", "%2C", StringComparison.Ordinal)})",
            Slot, new QuantityDef.CastManaSpent.Colors(), typeof(CastManaDrawInAGameTests), method, row, [helper]);
}
