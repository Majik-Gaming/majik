using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Tests.Definitions.Cases;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>A condition judged for a player who is casting a spell (CR 601.2b): every kind of condition is either refused
/// where the definition is built or answers for a player with no source permanent.</summary>
[Trait("Category", "Guard")]
public sealed class PlayerScopedConditionTests
{
    [Fact]
    public void EveryKindOfCondition_IsRefused_OrAnswersForAPlayer()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, new Sorcery("Fixture Spell", "{0}"), ZoneType.Hand);
        var examples = DefinitionCases.Inventory(typeof(CardDefinition).Assembly)
            .Where(type => type.IsSubclassOf(typeof(ConditionDef)))
            .Select(type => (ConditionDef)DefinitionCases.All[type].Example()!)
            .ToList();
        examples.Should().NotBeEmpty();

        var answered = 0;
        foreach (var condition in examples)
        {
            var build = () => new ModeLimit(condition, 1);
            if (!condition.AsksOnlyPlayers)
            {
                build.Should().Throw<ArgumentException>(condition.GetType().Name);
                continue;
            }
            build.Should().NotThrow(condition.GetType().Name);
            var ask = () => condition.HoldsFor(game.Alice, spell);
            ask.Should().NotThrow(condition.GetType().Name);
            answered++;
        }
        answered.Should().BeGreaterThan(5);
    }

    [Fact]
    public void YouControlACommander_IsTrueOnlyForTheOneWhoControlsIt()
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, format: Majik.Core.Rules.GameFormat.Commander);
        var spell = game.Place(game.Alice, new Sorcery("Fixture Spell", "{0}"), ZoneType.Hand);
        var condition = new ConditionDef.YouControl(new ObjectFilter.IsCommander());

        condition.HoldsFor(game.Alice, spell).Should().BeFalse("it is in the command zone (CR 903.3)");
        game.Place(game.Bob, (Permanent)game.CommandersOf(game.Alice)[0]);

        condition.HoldsFor(game.Alice, spell).Should().BeFalse("Bob controls it (CR 109.5)");
        condition.HoldsFor(game.Bob, spell).Should().BeTrue();
    }

    [Fact]
    public void YouControlYourCommander_AsksForACommanderThePlayerOwnsAndControls()
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, format: Majik.Core.Rules.GameFormat.Commander);
        var spell = game.Place(game.Alice, new Sorcery("Fixture Spell", "{0}"), ZoneType.Hand);
        var condition = new ConditionDef.YouControlYourCommander();

        condition.HoldsFor(game.Alice, spell).Should().BeFalse("it is in the command zone");
        game.Place(game.Bob, (Permanent)game.CommandersOf(game.Alice)[0]);
        condition.HoldsFor(game.Bob, spell).Should().BeFalse("it is not Bob's commander (CR 903.3)");
        game.Place(game.Alice, (Permanent)game.CommandersOf(game.Bob)[0]);
        condition.HoldsFor(game.Alice, spell).Should().BeFalse("nor is Bob's Alice's");
    }

    /// <summary>Each side of a joined condition is asked its own way: an opponent's board is read from the players given.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void JoinedConditions_AskEachSideForThePlayersGiven(bool either, bool bobIsGiven, bool holds)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Mind Stone");
        var spell = game.Place(game.Alice, new Sorcery("Fixture Spell", "{0}"), ZoneType.Hand);
        var artifact = new ConditionDef.YouControl(ObjectFilter.Is(CardType.Artifact));

        new ConditionDef.Joined(artifact, new ConditionDef.OpponentControls(artifact), either)
            .HoldsFor(game.Alice, spell, bobIsGiven ? [game.Alice, game.Bob] : [game.Alice]).Should().Be(holds);
    }

    [Fact]
    public void YouControlYourCommander_HoldsWithYourOwn()
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, format: Majik.Core.Rules.GameFormat.Commander);
        var spell = game.Place(game.Alice, new Sorcery("Fixture Spell", "{0}"), ZoneType.Hand);
        game.Place(game.Alice, (Permanent)game.CommandersOf(game.Alice)[0]);

        new ConditionDef.YouControlYourCommander().HoldsFor(game.Alice, spell).Should().BeTrue();
    }
}
