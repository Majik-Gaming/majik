using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class DestroyThenExileUntilNonlandSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        For("operand/destruction", "committed departure", nameof(DestroyThenExileUntilInAGameTests.AGraveyardReplacementStillLetsTheControllerChoose), [], ["Mind Stone", "Rest in Peace", "Grizzly Bears"]),
        For("operand/destruction", "last controller", nameof(DestroyThenExileUntilInAGameTests.TheControllerOfAnotherPlayersPermanentChoosesForTheirOwnLibrary), [true], ["Mind Stone", "Grizzly Bears", "Hill Giant", "Forest", "Wastes"]),
        For("operand/exile until nonland", "library order", nameof(DestroyThenExileUntilInAGameTests.TheControllerOfAnotherPlayersPermanentChoosesForTheirOwnLibrary), [false], ["Mind Stone", "Grizzly Bears", "Hill Giant", "Forest", "Wastes"]),
    ];

    private static SecondEffectGame For(string role, string property, string test, object[] row, string[] helpers)
    {
        var words = new DestroyThenExileUntilSpellGame().Words.Replace(",", "%2C", StringComparison.Ordinal);
        var citation = $"family:{InstructionSpellFamily.FamilyName}({DestroyThenExileUntilSpellGame.Partition};{words})";
        return new(new(InstructionSpellFamily.FamilyName, role, property, ReadTime.Resolve),
            DestroyThenExileUntilInAGameTests.Flourish, citation, "spell.Effect", new EffectDef.DestroyThenExileUntilNonland(new Affected.Target(0)),
            typeof(DestroyThenExileUntilInAGameTests), test, row, helpers);
    }
}
