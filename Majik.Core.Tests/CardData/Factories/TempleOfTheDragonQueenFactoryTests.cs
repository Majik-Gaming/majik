using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Temple of the Dragon Queen: a Dragon revealed or controlled lets it enter untapped, a color is chosen as it enters
/// (CR 614.1c, 614.12), and it taps for that color (CR 605.1a).
/// </summary>
[Trait("Color", "C")]
public class TempleOfTheDragonQueenFactoryTests
{
    private const string Temple = "Temple of the Dragon Queen";

    [Fact]
    public void Temple_IsNotBasic()
    {
        var land = (Land)NamedCardFactory.Create(Temple, new Player("Alice", 20));
        land.HasSupertype(CardSupertype.Basic).Should().BeFalse();
    }

    // Both entry questions are answered whichever is asked first: a color, or the Dragon to reveal.
    private static async Task<Permanent> Enters(TestGame game, ManaColor color, bool reveal = false)
    {
        for (var i = 0; i < 2; i++)
            game.Script(game.Alice).QueueChoice(options => options.Any(o => o is ManaColor)
                ? [color]
                : reveal ? [options[0]] : []);
        var land = (Permanent)await game.EnterAsync(game.Alice, Temple);
        game.Script(game.Alice).DiscardQueuedAnswers();
        return land;
    }

    [Theory]
    [InlineData(ManaColor.White, "W")]
    [InlineData(ManaColor.Blue, "U")]
    [InlineData(ManaColor.Black, "B")]
    [InlineData(ManaColor.Red, "R")]
    [InlineData(ManaColor.Green, "G")]
    public async Task Temple_ChosenColor_ProducesExactlyThatColor(ManaColor chosen, string pip)
    {
        using var game = new TestGame();
        var land = await Enters(game, chosen);
        if (land.IsTapped) land.Untap();
        game.SetTurn(game.Alice);

        var ability = land.Abilities.OfType<ManaAbility>().Should().ContainSingle("{T}: Add one mana of the chosen color").Subject;
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, ability))).Should().BeTrue();

        var expected = ManaCost.Parse(pip);
        var pool = game.Alice.ManaPool;
        (pool.White, pool.Blue, pool.Black, pool.Red, pool.Green, pool.Total).Should()
            .Be((expected.White, expected.Blue, expected.Black, expected.Red, expected.Green, 1));
    }

    [Fact]
    public async Task Temple_EntersTapped_WhenNoDragonRevealed_AndNoDragonControlled()
    {
        using var game = new TestGame();
        (await Enters(game, ManaColor.Red)).IsTapped.Should().BeTrue("no Dragon revealed and no Dragon controlled");
    }

    [Fact]
    public async Task Temple_EntersUntapped_WhenDragonRevealedFromHand()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);

        var land = await Enters(game, ManaColor.Red, reveal: true);

        land.IsTapped.Should().BeFalse("revealing a Dragon card this way lets it enter untapped");
    }

    [Fact]
    public async Task Temple_EntersTapped_WhenTheDragonInHandIsNotRevealed()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Shivan Dragon", ZoneType.Hand);

        (await Enters(game, ManaColor.Red)).IsTapped.Should().BeTrue("the reveal is a may");
    }

    [Fact]
    public async Task Temple_EntersUntapped_WhenControllerControlsADragon()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Shivan Dragon");

        (await Enters(game, ManaColor.Red)).IsTapped.Should().BeFalse("controlling a Dragon lets it enter untapped");
    }

    [Fact]
    public async Task Temple_EntersTapped_WhenOnlyOpponentControlsADragon()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Shivan Dragon");

        (await Enters(game, ManaColor.Red)).IsTapped.Should().BeTrue(
            "only the controller's Dragons count ('you control a Dragon')");
    }

    [Fact]
    public async Task Temple_NonDragonPermanents_DoNotCount()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Grizzly Bears");

        (await Enters(game, ManaColor.Red)).IsTapped.Should().BeTrue(
            "a non-Dragon creature does not satisfy 'you control a Dragon'");
    }

    [Fact]
    public void Temple_Create_ThrowsOnNullOwner()
    {
        var act = () => NamedCardFactory.Create(Temple, null!);
        act.Should().Throw<ArgumentNullException>();
    }
}
