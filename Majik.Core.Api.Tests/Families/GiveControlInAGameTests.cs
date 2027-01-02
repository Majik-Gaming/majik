using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GiveControlInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WrongTurnGivesTheCreatureToTheNamedOpponent(int seats)
    {
        const string name = "Wrong Turn";
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var recipient = game.Players[^1];
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var equipment = (Permanent)game.Place(game.Alice, "Bonesplitter");
        equipment.AttachTo(creature);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "CCU");

        var script = game.Script(game.Alice);
        Assert.True(await game.CastAsync(game.Alice, spell, recipient, creature),
            string.Join(", ", script.UnavailableCasts.Concat(script.ActionsReversed)));
        await game.ResolveAsync();

        Assert.Same(recipient, creature.Controller);
        Assert.Same(game.Alice, creature.Owner);
        Assert.Same(game.Alice, equipment.Controller);
        Assert.Same(creature, equipment.AttachedTo);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(recipient, creature.Controller);
    }
}
