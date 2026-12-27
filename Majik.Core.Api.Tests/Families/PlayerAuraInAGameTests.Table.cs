using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlayerAuraInAGameTests
{
    /// <summary>CR 508.3b. Each combat has its own declaration, and the Aura's controller then controls the trigger (CR 603.3a).</summary>
    [Fact]
    public async Task EachCombatIsReadAloneAndAStolenAuraTriggersForItsNewController()
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain", "Mountain"]), carol: new(), dave: new(Deck: ["Mountain"]));
        var dave = game.Players[3];
        var aura = await EnchantCarol(game);
        var first = Ready(game, game.Bob);
        var second = Ready(game, game.Bob);
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);

        await Attack(first, game.Carol);
        await game.ResolveAsync();
        Assert.Equal(1, game.Alice.Zones.Hand.Count);

        await Attack(second, dave);
        Assert.Empty(game.Services.Stack.GetAll());

        first.Untap();
        aura.ChangeController(dave);
        await Attack(first, game.Carol);
        Assert.Same(dave, Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll())).Controller);
        await game.ResolveAsync();
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
        Assert.Equal(1, dave.Zones.Hand.Count);

        async Task Attack(Permanent attacker, Player defender)
        {
            await DefendingPlayerDamageInAGameTests.Declare(game, game.Bob, (attacker, defender));
            await DefendingPlayerDamageInAGameTests.Announce(game, game.Bob);
        }
    }

    /// <summary>CR 303.4c, 800.4a. The trigger outlives its host and the attacker, and goes with its controller.</summary>
    [Theory]
    [InlineData("host", 1, ZoneType.Graveyard)]
    [InlineData("attacker", 1, ZoneType.Battlefield)]
    [InlineData("controller", 0, null)]
    public async Task ASeatThatLeavesWithTheTriggerWaiting(string who, int drawn, ZoneType? auraIn)
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain"]), carol: new(), dave: new());
        var aura = await EnchantCarol(game);
        var alice = game.Alice;
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers);
        await DefendingPlayerDamageInAGameTests.Declare(game, game.Bob, (Ready(game, game.Bob), game.Carol));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Bob);
        Assert.Single(game.Services.Stack.GetAll());

        var departure = game.Game.ConcedeWhenNextChecked(who == "host" ? game.Carol : who == "attacker" ? game.Bob : alice);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);

        Assert.Empty(game.Services.Stack.GetAll());
        Assert.Equal(drawn, alice.Zones.Hand.Count);
        if (auraIn is { } zone) Assert.Equal(zone, aura.Zone);
        else Assert.NotEqual(ZoneType.Battlefield, aura.Zone);
    }

    /// <summary>CR 303.4f. The fixture's name says nothing about a player, so the bots cannot tell whom the Aura helps:
    /// they enchant an opponent, as they do when they cast it.</summary>
    [Theory]
    [InlineData("heuristic")]
    [InlineData("client")]
    public async Task ABotNeverEnchantsItselfWithAnAuraWhoseEffectItCannotRead(string strategy)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, strategy == "heuristic" ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 31)));
        var moved = Make(game, "player");
        game.MoveOntoBattlefield(game.Alice, moved);
        Assert.Same(game.Bob, moved.Enchanted);
        Assert.Same(game.Bob, (await game.EnterAsync(game.Alice, Make(game, "player"))).Enchanted);
    }

    private static async Task<Permanent> EnchantCarol(TestGame game)
    {
        var aura = Make(game, "player", includeWitness: true);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, aura, game.Carol), CastRefusals(game));
        await game.ResolveAsync();
        Assert.Same(game.Carol, aura.Enchanted);
        return aura;
    }
}
