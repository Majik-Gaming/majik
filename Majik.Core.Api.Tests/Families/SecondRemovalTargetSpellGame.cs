using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SecondRemovalTargetSpellGame : BoardSpellGame
{
    internal override string Row => SecondRemovalTargetSpellRow.Partition;
    internal override string Words =>
        "exile target artifact or enchantment. If you cast this spell during your main phase, you may exile up to one other target artifact or enchantment";

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("your main phase", "your end step", StringComparison.Ordinal),
        Words.Replace("you may exile", "exile", StringComparison.Ordinal),
        Words.Replace("one other target", "one target", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var first = game.Place(foe, "Mind Stone");
        var second = game.Place(foe, "Glorious Anthem");
        game.SetTurn(casters[0]);
        var destroy = words.StartsWith("destroy ", StringComparison.Ordinal);
        foreach (var player in casters)
        {
            game.Script(player).OtherTargets = request => request.CopyRetarget is null ? [second] : [];
            game.Script(player).OtherOptionalAnswer = () => true;
        }

        var destination = destroy ? ZoneType.Graveyard : ZoneType.Exile;
        return new(() => $"{first.Zone}/{second.Zone}", $"{destination}/{destination}") { Chosen = [first] };
    }
}

[Trait("Category", "Guard")]
public sealed class SecondRemovalTargetRowProofTests
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private const string Row = SecondRemovalTargetSpellRow.Partition;
    private const string Citation = "line." + Family;

    [Fact, ProvesFamily(Citation, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(Family, $"{Row};{new SecondRemovalTargetSpellGame().Words}"));

    [Theory, ProvesFamily(Citation, Scenario.ThreeSeats, Partition = Row)]
    [InlineData(SecondRemovalTargetInAGameTests.Dust)]
    [InlineData(SecondRemovalTargetInAGameTests.Crush)]
    public Task PlayedAtFourSeats(string name) => SpellRowGame.For(Row).PlayCard(name, Variant.Plain, 4);

    [Theory, ProvesFamily(Citation, Scenario.ControlChange, Partition = Row)]
    [InlineData(SecondRemovalTargetInAGameTests.Dust)]
    [InlineData(SecondRemovalTargetInAGameTests.Crush)]
    public Task AnotherSeatCastsTheOwnersCard(string name) => SpellRowGame.For(Row).PlayCard(name, Variant.ControlChange);

    [Theory, ProvesFamily(Citation, Scenario.Copy, Partition = Row)]
    [InlineData(SecondRemovalTargetInAGameTests.Dust)]
    [InlineData(SecondRemovalTargetInAGameTests.Crush)]
    public Task TheCopyAndOriginalResolve(string name) => SpellRowGame.For(Row).PlayCard(name, Variant.Copy);

    [Theory, ProvesFamily(Citation, Scenario.LastKnownInformation, Partition = Row)]
    [InlineData(SecondRemovalTargetInAGameTests.Dust)]
    [InlineData(SecondRemovalTargetInAGameTests.Crush)]
    public Task CounteredAndCastAgain(string name) =>
        ((BoardSpellGame)SpellRowGame.For(Row)).CounteredThenCastAgain(name, Variant.Plain);

    [Theory]
    [InlineData(SecondRemovalTargetInAGameTests.Dust)]
    [InlineData(SecondRemovalTargetInAGameTests.Crush)]
    public void BothTargetsAndTheirDistinctnessRoundTrip(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var words = card.OracleText!;
        var family = new InstructionSpellFamily();
        var reading = family.Read(card, words);
        Assert.NotNull(reading);
        Assert.Equal(words, family.TryRender(reading));
        Assert.Null(new TargetedRemovalSpellFamily().Read(card, words));
        Assert.Null(new DestroySeveralTargetsFamily().Read(card, words));
        Assert.Equal(0, family.DefineSpell(reading)!.Targets[1].Rules.DistinctFromRequest);
        Assert.True(card.IsImplemented);
    }
}
