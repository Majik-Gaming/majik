using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class AttackHistoryExileThreeSeatTests
{
    private const string Worf = "Worf, Defiant Commander";

    [Fact]
    [ThreeSeatProof(Worf, 2, OpponentWordings.AnOpponent)]
    public async Task TheTokenAndAnotherAttackerExileOneCardForEachOpponent()
    {
        var deck = new TestSeat(Deck: ["Forest", "Plains", "Mountain", "Island"]);
        using var game = new TestGame(deck, deck, deck);
        game.SetTurn(game.Alice);
        game.Enter(game.Alice, Worf);
        await game.ResolveAsync();

        var token = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.IsToken);
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        other.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(token, game.Bob), new(other, game.Carol)]));

        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(2, game.Alice.Zones.Exile.GetCards().Count());
        Assert.All(game.Alice.Zones.Exile.GetCards().Cast<Card>(),
            card => Assert.Same(game.Alice, card.RuntimeExileLandPlayAllowedPlayer));
        Assert.Empty(game.Bob.Zones.Exile.GetCards());
        Assert.Empty(game.Carol.Zones.Exile.GetCards());
    }
}
