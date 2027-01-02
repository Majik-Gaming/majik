using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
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
    public async Task TradingABorrowedCreatureToYourselfKeepsItAfterCleanup(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var owner = game.Players[^1];
        var target = (Permanent)game.Place(owner, "Grizzly Bears");
        var trader = (Permanent)game.Place(you, "Bazaar Trader");
        trader.ClearSummoningSickness();
        var artifact = (Permanent)game.Place(you, "Mind Stone");
        var land = (Permanent)game.Place(you, "Mountain");
        var enchantment = (Permanent)game.Place(you, "Glorious Anthem");
        var enemyArtifact = (Permanent)game.Place(owner, "Mind Stone");
        game.SetTurn(you, turn: 2);
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(target, you));

        var ability = Assert.Single(trader.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(you, ability, you, target));
        var requests = game.Script(you).TargetRequestsSeen;
        Assert.Equal(game.Players, requests[0].LegalCandidates.OfType<Majik.Core.Players.Player>());
        Assert.Contains(artifact, requests[1].LegalCandidates);
        Assert.Contains(land, requests[1].LegalCandidates);
        Assert.DoesNotContain(enchantment, requests[1].LegalCandidates);
        Assert.DoesNotContain(enemyArtifact, requests[1].LegalCandidates);
        await game.ResolveAsync();
        game.Services.Effects.ExpireEndOfTurn();

        Assert.Same(you, target.Controller);
        Assert.Same(owner, target.Owner);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDefectorDrawsEvenIfTheSourceLeavesBeforeResolution(int seats)
    {
        using var seatCount = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var recipient = game.Players[^1];
        var defector = (Permanent)game.Place(you, "Humble Defector");
        defector.ClearSummoningSickness();
        var first = game.Place(you, "Mountain", ZoneType.Library);
        var second = game.Place(you, "Island", ZoneType.Library);
        game.SetTurn(you, turn: 2);

        Assert.True(await game.ActivateAsync(you, Assert.Single(defector.Abilities.OfType<ActivatedAbility>()), recipient));
        game.Leave(defector, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Contains(first, you.Zones.Hand.CardsView);
        Assert.Contains(second, you.Zones.Hand.CardsView);
        Assert.Equal(ZoneType.Exile, defector.Zone);
        Assert.Same(you, defector.Owner);
    }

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
