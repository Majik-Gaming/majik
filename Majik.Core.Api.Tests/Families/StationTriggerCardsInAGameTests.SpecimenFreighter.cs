using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StationTriggerCardsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Specimen Freighter", 4)]
    public Task SpecimenFreighterAttacksAndMillsTheDefender(int seats) => SpecimenFreighterMillsTheDefender(seats);

    private static async Task SpecimenFreighterMillsTheDefender(int seats)
    {
        using var game = Table.New(deck: ["Wastes", "Wastes", "Wastes", "Wastes"], atLeast: seats);
        var ship = (Permanent)game.Place(game.Alice, "Specimen Freighter");
        var defender = game.Players.Last();
        var cards = defender.Zones.Library.GetCards().ToArray();
        var mills = game.Record<KeywordActionEvent>();
        await Station(game, ship, 9);
        ship.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(ship, defender)]));

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        var mill = Assert.Single(mills, item => item.Action == KeywordActionFamilies.Mill);
        Assert.Same(defender, mill.Player);
        Assert.Equal(cards, mill.Objects);
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
    }
}
