using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A delayed ability keeps the object it was made for (CR 400.7, 603.7), whoever controls or owns it.</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("a creature that left and returned before or after the delayed ability was made is another object (CR 400.7)")]
public sealed class DelayedCombatIdentityInAGameTests
{
    private static Permanent Put(TestGame game, Player who, string name)
    {
        var card = (Permanent)game.Place(who, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static async Task Block(TestGame game, Permanent attacker, params Permanent[] blockers)
    {
        var (active, defender) = (attacker.Controller!, blockers[0].Controller!);
        await WatchedAttackCohortInAGameTests.Declare(game, active, (attacker, defender));
        var declared = new BlockPlan([.. blockers.Select(b => new BlockerDeclaration(b, attacker))]);
        var request = new BlockRequest(defender, [attacker], blockers);
        Assert.Null(request.Check(declared));
        using var scope = game.Game.EnterScope();
        BlockDeclaring.Commit([new BlockProposal(request) { Declared = declared, Checked = true }], game.Game.Combat!, game.Services.EventBus);
        await DefendingPlayerDamageInAGameTests.Announce(game, active);
    }

    private static void Blink(TestGame game, Permanent card)
    {
        var before = card.Ref;
        game.Leave(card, ZoneType.Exile);
        game.Enter(card.Owner!, card);
        Assert.NotEqual(before, card.Ref);
    }

    [Theory]
    [InlineData("Tangle Asp", false)]
    [InlineData("Tangle Asp", true)]
    [InlineData("Venom", false)]
    [InlineData("Venom", true)]
    [InlineData("Arrogant Bloodlord", false)]
    [InlineData("Arrogant Bloodlord", true)]
    [InlineData("Cinder Wall", false)]
    [InlineData("Cinder Wall", true)]
    [InlineData("Wall of Tears", false)]
    [InlineData("Wall of Tears", true)]
    public async Task ACreatureThatBlinksIsNoLongerTheOneNamed(string name, bool scheduled)
    {
        using var game = Table.New(atLeast: 3);
        var attacker = Put(game, game.Bob, "Llanowar Elves");
        var source = name == "Venom" ? (Permanent)game.Place(game.Alice, name) : Put(game, game.Alice, name);
        var blocker = source;
        if (name == "Venom") source.AttachAura(blocker = Put(game, game.Alice, "Hill Giant"));
        await Block(game, attacker, blocker);
        Assert.NotNull(game.Services.Stack.Top);
        var blinked = name is "Arrogant Bloodlord" or "Cinder Wall" ? source : attacker;
        if (!scheduled) Blink(game, blinked);
        await game.ResolveAsync();
        if (scheduled)
        {
            Assert.NotEmpty(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
            Blink(game, blinked);
        }
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.True(blinked.IsPresentOnBattlefield);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
    }

    [Theory]
    [InlineData("host")]
    [InlineData("none")]
    [InlineData("stolen")]
    [InlineData("token")]
    public async Task ContemptOnAnotherPlayersCreature(string how)
    {
        using var game = Table.New(atLeast: 4);
        var host = Put(game, game.Bob, "Hill Giant");
        if (how == "token") host = Assert.Single(TokenFactory.CreateCopies(host, game.Bob, zones: game.Services.Zones));
        if (how == "stolen") host.ChangeController(game.Players[2]);
        var aura = (Permanent)game.Place(game.Alice, "Contempt");
        aura.AttachAura(host);
        await WatchedAttackCohortInAGameTests.Declare(game, host.Controller!, (host, game.Alice));
        Assert.Same(game.Alice, Assert.IsAssignableFrom<TriggeredAbility>(game.Services.Stack.Top).Controller);
        if (how == "host")
        {
            Blink(game, host);
            game.CheckStateBasedActions();
        }
        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        if (how == "host")
        {
            Assert.True(host.IsPresentOnBattlefield);
            Assert.Equal(ZoneType.Graveyard, aura.Zone);
            return;
        }
        Assert.Contains(aura, game.Alice.Zones.Hand.CardsView);
        Assert.False(host.IsPresentOnBattlefield);
        if (how == "token") Assert.DoesNotContain(host, game.Bob.Zones.Hand.CardsView);
        else Assert.Contains(host, game.Bob.Zones.Hand.CardsView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStolenOutriggerGoesOnTopOfItsOwnersLibrary(bool token)
    {
        using var game = Table.New(deck: ["Island", "Island"], atLeast: 4);
        var card = Put(game, game.Alice, "Saprazzan Outrigger");
        if (token) card = Assert.Single(TokenFactory.CreateCopies(card, game.Alice, zones: game.Services.Zones));
        card.ChangeController(game.Players[2]);
        await WatchedAttackCohortInAGameTests.Declare(game, game.Players[2], (card, game.Bob));
        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.False(card.IsPresentOnBattlefield);
        if (token) Assert.DoesNotContain(card, game.Alice.Zones.Library.CardsView);
        else Assert.Same(card, game.Alice.Zones.Library.CardsView[0]);
    }

    [Fact]
    public async Task ThreeBlockersGetThreeAbilitiesAndTheWallNone()
    {
        using var game = Table.New(atLeast: 4);
        var basilisk = Put(game, game.Alice, "Thicket Basilisk");
        Permanent[] blockers = [Put(game, game.Bob, "Hill Giant"), Put(game, game.Bob, "Grizzly Bears"),
            Put(game, game.Bob, "Llanowar Elves"), Put(game, game.Bob, "Wall of Junk")];
        await Block(game, basilisk, blockers);
        await game.ResolveAsync();
        var waiting = game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().ToArray();
        Assert.Equal(3, waiting.Count(w => w.Source == basilisk));
        Assert.Equal(4, waiting.Length);
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.Equal(3, blockers.Count(b => b.Zone == ZoneType.Graveyard));
        Assert.Contains(blockers[3], game.Bob.Zones.Hand.CardsView);
        Assert.True(basilisk.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(0, "none")]
    [InlineData(1, "none")]
    [InlineData(0, "self")]
    [InlineData(0, "sourceBlinks")]
    [InlineData(0, "targetBlinks")]
    [InlineData(0, "shield")]
    public async Task GoblinSappers(int which, string how)
    {
        using var game = Table.New(atLeast: 4);
        var sappers = Put(game, game.Alice, "Goblin Sappers");
        var target = how == "self" ? sappers : Put(game, game.Alice, "Hill Giant");
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, which == 0 ? "RR" : "RRRR");
        var ability = sappers.Abilities.OfType<ActivatedAbility>().ElementAt(which);
        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        if (how == "sourceBlinks") Blink(game, sappers);
        if (how == "targetBlinks") Blink(game, target);
        await game.ResolveAsync();
        if (how == "shield")
            using (game.Game.EnterScope()) CountersService.Add(target, CounterType.Shield, 1);
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        // CR 608.2b: with its only target illegal the ability does nothing.
        Assert.Equal(how is "targetBlinks" or "shield" ? ZoneType.Battlefield : ZoneType.Graveyard, target.Zone);
        if (how != "self")
            Assert.Equal(which == 1 || how is "sourceBlinks" or "targetBlinks" ? ZoneType.Battlefield : ZoneType.Graveyard, sappers.Zone);
    }

    [Theory]
    [InlineData("blink")]
    [InlineData("stolen")]
    [InlineData("back")]
    public async Task WingsHost(string how)
    {
        using var game = Table.New(atLeast: 4);
        var wings = (Permanent)game.Place(game.Alice, "Wings of Hubris");
        var host = Put(game, game.Alice, "Hill Giant");
        using (game.Game.EnterScope()) wings.AttachTo(host);
        Assert.True(host.HasEffectiveKeyword("Flying"));
        game.SetTurn(game.Alice, turn: 2);
        Assert.True(await game.ActivateAsync(game.Alice, wings.Abilities.OfType<ActivatedAbility>().First(a => a.Label!.Contains("Sacrifice this"))));
        if (how == "blink") Blink(game, host);
        await game.ResolveAsync();
        if (how != "blink") host.ChangeController(game.Bob);
        if (how == "back") host.ChangeController(game.Alice);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(how == "back" ? ZoneType.Graveyard : ZoneType.Battlefield, host.Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlayerLeavesBeforeTheStep(bool controller)
    {
        using var game = Table.New(atLeast: 4);
        var wall = Put(game, game.Alice, "Wall of Tears");
        var attacker = Put(game, game.Bob, "Hill Giant");
        await Block(game, attacker, wall);
        await game.ResolveAsync();
        using (game.Game.EnterScope()) game.Game.Leave(controller ? game.Alice : game.Players[3], LeaveReason.Conceded);
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        // CR 800.4d: a trigger of a player who left isn't put on the stack.
        Assert.Equal(controller ? ZoneType.Battlefield : ZoneType.Hand, attacker.Zone);
    }

    [Fact]
    public async Task BrackwaterUnearthedIsGoneForGoodAtTheEndStep()
    {
        using var game = Table.New(atLeast: 2);
        var card = (Permanent)game.Place(game.Alice, "Brackwater Elemental", ZoneType.Graveyard);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, "2U");
        Assert.True(await game.ActivateAsync(game.Alice, card.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();
        Assert.True(card.IsPresentOnBattlefield);
        await WatchedAttackCohortInAGameTests.Declare(game, game.Alice, (card, game.Bob));
        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.True(card.IsPresentOnBattlefield);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Exile, card.Zone);
    }
}
