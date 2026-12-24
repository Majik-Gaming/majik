using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>CR 701.26: the bot taps the other player's untapped creatures and untaps its own tapped ones, not the reverse.
/// </summary>
public sealed class TapUntapTargetTests
{
    private static Permanent Put(TestGame game, Player owner, string name, bool tapped = false)
    {
        var card = (Permanent)game.Place(owner, name);
        card.ClearSummoningSickness();
        if (tapped) card.Tap();
        return card;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task TheBot_UntapsItsOwnAndTapsTheOthers(int ability)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var pike = Put(game, game.Alice, "Fleet Captain Christopher Pike");
        Permanent[] mine = [Put(game, game.Alice, "Grizzly Bears", tapped: true), Put(game, game.Alice, "Hill Giant", tapped: true)];
        Permanent[] theirs = [Put(game, game.Bob, "Grizzly Bears"), Put(game, game.Bob, "Hill Giant")];
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, BotSeat.ConfigFor("Default", seed: 1, "heuristic")));
        game.AddMana(game.Alice, "CC");

        (await game.ActivateAsync(game.Alice, pike.Abilities.OfType<ActivatedAbility>().ElementAt(ability)))
            .Should().BeTrue();
        await game.ResolveAsync();

        var (changed, left) = ability == 0 ? (mine, theirs) : (theirs, mine);
        changed.Should().OnlyContain(p => p.IsTapped == (ability == 1));
        // The others are as they were: the opponent's untapped, the bot's own tapped.
        left.Should().OnlyContain(p => p.IsTapped == (ability == 1));
    }
}
