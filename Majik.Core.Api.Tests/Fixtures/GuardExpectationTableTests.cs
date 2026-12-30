using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.TestSupport;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class GuardExpectationTableTests
{
    [Theory]
    [InlineData("tap.activated\tCard")]
    [InlineData("tap.activated\tCard\t[")]
    [InlineData("tap.activated\tCard\tnull\t")]
    [InlineData("tap.activated\tCard\tnull\twhy\textra")]
    [InlineData("tap.activated\tCard\tnull\ntap.activated\tCard\tnull")]
    [InlineData("tap.activted\tCard\tnull")]
    public void MalformedOrDuplicateRowsFail(string text) =>
        Assert.Throws<InvalidOperationException>(() => GuardExpectations.Read(text));

    [Theory]
    [InlineData("constructed.trigger\tCascade\tfalse", "Cascade | true")]
    [InlineData("constructed.trigger\tCascade\ttrue\nconstructed.trigger\tcascade\ttrue", "Cascade | true")]
    [InlineData("constructed.later\tFlashback\tnull", "Flashback | null | #6320")]
    [InlineData("constructed.activation\tCrew\ttrue\t#6320", "Crew | true")]
    public void ConstructedGroupsRequireTheirPayloadAndCaseInsensitiveKeys(string text, string example)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => GuardExpectations.Read(text));
        Assert.Contains(GuardExpectations.Path, failure.Message);
        Assert.Contains(example, failure.Message);
    }

    [Theory]
    [InlineData("counted.size\tGatebreaker Ram\t[2]", "Gatebreaker Ram | [2,2]")]
    [InlineData("counted.size\tGatebreaker Ram\t[2,2.5]", "Gatebreaker Ram | [2,2]")]
    [InlineData("counted.size\tGatebreaker Ram\t[2,2]\ncounted.size\tGatebreaker Ram\t[2,2]", "Gatebreaker Ram | [2,2]")]
    [InlineData("pump.claim.enters\tAffa Guard Hound\t0", "Affa Guard Hound | 1")]
    [InlineData("pump.claim.enters\tAffa Guard Hound\t1\twhy", "Affa Guard Hound | 1")]
    [InlineData("pump.claim.invalid\tAffa Guard Hound\t1", "Affa Guard Hound | 1")]
    [InlineData("pump.read.spell-team\t[\"Charge\",0]\t\"text\"", "[\"Charge\",1]")]
    [InlineData("pump.read.spell-team\t[\"Charge\",1]\t\" \"", "[\"Charge\",1]")]
    [InlineData("pump.read.spell-team\t[\"Charge\",1]\t\"text\"\npump.read.spell-grant\t[\"Charge\", 1]\t\"text\"", "[\"Charge\",1]")]
    public void CountAndPumpRowsRequireTheirOwnSchema(string text, string example)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => GuardExpectations.Read(text));
        Assert.Contains(GuardExpectations.Path, failure.Message);
        Assert.Contains(example, failure.Message);
    }

    [Fact]
    public void ATapBoardTestsOneAbility_ChosenByItsPrintedLine()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Crookclaw Elder");
        var abilities = source.Abilities.OfType<ActivatedAbility>().Reverse().ToArray();

        const string wizardLine = "Tap two untapped Wizards you control: Target creature gains flying until end of turn";
        var chosen = Assert.Single(TapCostClassGuardTests.TapAbilitiesFor(abilities, source.Name, wizardLine));
        Assert.Contains("Wizards", chosen.Label);
        Assert.Throws<InvalidOperationException>(() =>
            TapCostClassGuardTests.TapAbilitiesFor(abilities, source.Name, line: null));
        Assert.Throws<InvalidOperationException>(() =>
            TapCostClassGuardTests.TapAbilitiesFor(abilities.Where(ability => ability != chosen), source.Name, wizardLine));
    }

    [Theory]
    [InlineData("Shared Discovery", 1, 0)]
    [InlineData("Group Project", 0, 1)]
    public void ThePrintedSpellNeedsItsOwnTypedTapCost(string name, int required, int flashback)
    {
        var definition = NamedCardFactory.RequireDefinition(name);
        var face = Assert.Single(definition.Faces);
        Assert.True(TapCostClassGuardTests.HasSpellTapCost(name, definition, required, flashback));
        Assert.False(TapCostClassGuardTests.HasSpellTapCost(name, definition, flashback, required));

        var withoutCost = new CardDefinition(name, definition.Layout, Seq.Of(new FaceDef(face.Printed, spell: face.Spell)));
        Assert.False(TapCostClassGuardTests.HasSpellTapCost(name, withoutCost, required, flashback));
    }
}
