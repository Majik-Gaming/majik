using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MillInstructionInAGameTests
{
    [Fact]
    public async Task TheHitPlayerMillsAfterAChangeOfController()
    {
        const string name = "Shriekgeist";
        using var game = new TestGame(carol: new(), dave: new(), definitions: Definition(name));
        var attacker = (Permanent)game.Place(game.Alice, name);
        var controller = game.Bob;
        attacker.ChangeController(controller);
        attacker.ClearSummoningSickness();
        var (first, second) = StockVictim(game, game.Carol);
        game.Place(controller, "Swamp", ZoneType.Library);
        game.Script(controller).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Carol)]));

        await game.RunTurnAsync(controller);

        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Empty(game.Script(controller).TargetRequestsSeen);
    }

    [Fact]
    public async Task TheDefenderMillsAfterTheAttackerLeavesCombat()
    {
        const string name = "Nemesis of Reason";
        using var game = new TestGame(carol: new(), dave: new(), definitions: Definition(name));
        var attacker = (Permanent)game.Place(game.Alice, name);
        attacker.ClearSummoningSickness();
        var (first, second) = StockVictim(game, game.Carol);
        var other = game.Place(game.Bob, "Forest", ZoneType.Library);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Alice, (attacker, game.Carol));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        game.Leave(attacker, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(ZoneType.Library, other.Zone);
        Assert.Empty(game.Script(game.Alice).TargetRequestsSeen);
        Assert.False(game.Carol.HasLost);
    }

    [Theory]
    [InlineData("When this creature enters, that player mills two cards.")]
    [InlineData("When this creature enters, defending player mills two cards.")]
    [InlineData("When this creature enters, target player mills two cards and becomes the monarch.")]
    [InlineData("When this creature enters, each opponent mills two cards at random.")]
    [InlineData("When this creature enters, you may have target player mill two cards, then you gain 2 life.")]
    [InlineData("Whenever this creature attacks, defending player mills two cards and draws a card.")]
    public void ATriggerRefusesAnUnavailablePlayerOrAnUnreadRider(string text)
    {
        var fixture = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = text };
        Assert.Null(new TriggeredLineFamily().Read(fixture, text));
    }

    [Fact]
    public void AQuotedTokenAttackNeedsItsOwnCreationProof()
    {
        const string text = "Whenever this token attacks, you may mill a card.";
        var fixture = new CardEntity { Name = "Minion", TypeLine = "Token Creature — Minion", OracleText = text };
        Assert.Null(new TriggeredLineFamily().Read(fixture, text));
    }

    private static (Card First, Card Second) StockVictim(TestGame game, Player player) =>
        (game.Place(player, "Forest", ZoneType.Library), game.Place(player, "Island", ZoneType.Library));
}
