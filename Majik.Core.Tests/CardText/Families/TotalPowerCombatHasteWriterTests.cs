using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class TotalPowerCombatHasteWriterTests
{
    private const string Printed = "Formidable \u2014 At the beginning of combat on your turn, "
        + "if creatures you control have total power 8 or greater, target creature you control gains haste until end of turn.";

    [Fact]
    public void TheNamedCardReadsAndWritesTheWholeTypedFrame()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Surrak, the Hunt Caller")!;
        var paragraph = PrintedLines.Of(row).Single(line => line.Number == 1);
        var family = new TriggeredLineFamily();
        var reading = family.Read(row, paragraph).Should().BeOfType<LineReading>().Which;
        family.TryRender(reading).Should().Be(Printed);
        var frame = family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.When.Should().Be(new TriggerDef.YourStep(StepStateType.BeginningOfCombat));
        frame.If.Should().Be(new ConditionDef.CreaturesYouControlTotalPower(8));
        frame.Effect.Should().Be(EffectDef.Grant(new Affected.Target(0), "Haste"));
        frame.Targets.Should().ContainSingle().Which.Description.Should().Be("target creature you control");

        var writer = (IAbilitySourceWriter)family;
        writer.TryWriteAbility(frame, row.Name).Should().NotBeNull();
        var unrestricted = new TriggeredAbilityDef(frame.When, frame.Effect, Seq.Of(TargetSpec.CreaturePermanent))
        {
            If = frame.If, Word = frame.Word,
        };
        writer.TryWriteAbility(unrestricted, row.Name).Should().BeNull();
    }

    [Theory]
    [InlineData("your turn", "each turn")]
    [InlineData("total power 8 or greater", "total power 8 or less")]
    [InlineData("total power 8 or greater", "total power X or greater")]
    [InlineData("creatures you control have total power", "attacking creatures you control have total power")]
    [InlineData("target creature you control", "target creature")]
    [InlineData("target creature you control", "another target creature you control")]
    [InlineData("gains haste", "gains trample")]
    [InlineData("until end of turn", "until your next turn")]
    public void TheProvedPartitionRefusesChangedTimingConditionsTargetsAndEffects(string original, string changed)
    {
        var line = Printed.Replace(original, changed, StringComparison.Ordinal);
        new TriggeredLineFamily().Read(Host(line), line).Should().BeNull();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void QuotedDuplicatesCannotSupplyOrSuppressAnOwnedCombatTrigger(bool genuine, bool quotedFirst)
    {
        const string quoted = "Equipped creature has \u201cFlying\n" + Printed + "\nTrample.\u201d";
        var row = Host(!genuine ? quoted : quotedFirst ? quoted + "\n" + Printed : Printed + "\n" + quoted);
        var family = new TriggeredLineFamily();
        family.Read(row, Printed).Should().BeNull();
        PrintedLines.Of(row).Where(line => family.Read(row, line) is not null).Should().HaveCount(genuine ? 1 : 0);

        using var game = new TestGame();
        var raw = game.Place(game.Alice, "Grizzly Bears");
        OracleTriggeredAbilityBinder.Bind(raw, row, game.Alice).Should().HaveCount(genuine ? 1 : 0);
    }

    private static CardEntity Host(string text) => new() { Name = "Creature Fixture", TypeLine = "Creature", OracleText = text };
}
