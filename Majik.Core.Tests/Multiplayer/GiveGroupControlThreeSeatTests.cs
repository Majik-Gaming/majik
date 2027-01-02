using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class GiveGroupControlThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Bilbo's Burglaring", 1, OpponentWordings.EachOpponent, "4UU", "Mind Stone", true)]
    [ThreeSeatCase("Blatant Thievery", 1, OpponentWordings.EachOpponent, "4UUU", "Forest", false)]
    [ThreeSeatCase("Mass Mutiny", 1, OpponentWordings.EachOpponent, "3RR", "Grizzly Bears", true)]
    [ThreeSeatCase("Molten Primordial", 2, OpponentWordings.EachOpponent, "", "Grizzly Bears", true)]
    [ThreeSeatCase("Tempted by the Oriq", 1, OpponentWordings.EachOpponent, "1UUU", "Grizzly Bears", true)]
    public async Task EachOpponentHasASeparateTargetRequest(string name, string mana, string targetName, bool optional)
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var bob = game.Bob;
        var carol = game.Carol!;
        var cards = game.Players.ToDictionary(seat => seat, seat => game.Place(seat, targetName));
        var requests = new List<Card>();
        var script = game.Script(you);
        script.OtherTargets = request =>
        {
            Assert.Equal(optional ? 0 : 1, request.MinTargets);
            Assert.Equal(1, request.MaxTargets);
            var card = Assert.IsAssignableFrom<Card>(Assert.Single(request.LegalCandidates));
            requests.Add(card);
            return optional && card == cards[bob] ? [] : [card];
        };
        game.SetTurn(you);
        if (name == "Molten Primordial") await game.EnterAsync(you, name);
        else await Cast(game, name, mana);
        await game.ResolveAsync();

        Assert.Equal([cards[bob], cards[carol]], requests);
        Assert.Same(you, cards[you].Controller);
        Assert.Same(optional ? bob : you, cards[bob].Controller);
        Assert.Same(you, cards[carol].Controller);
        Assert.Same(carol, cards[carol].Owner);
    }

    [Theory]
    [ThreeSeatCase("Brooding Saurian", 1, OpponentWordings.EachPlayer, false)]
    [ThreeSeatCase("Homeward Path", 2, OpponentWordings.EachPlayer, true)]
    public async Task AllThreeOwnersGetTheirPermanentsBack(string name, bool activated)
    {
        using var game = new TestGame(carol: new());
        var players = game.Players;
        var cards = players.Select(player => (Permanent)game.Place(player, "Grizzly Bears")).ToArray();
        var source = game.Place(game.Alice, name);
        for (var i = 0; i < cards.Length; i++)
            game.Services.Effects.Register(ControlEffects.Gain(cards[i], players[(i + 1) % players.Count]));
        if (activated)
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        else
        {
            game.SetTurn(game.Carol!);
            await game.BeginStepAsync(StepStateType.End);
        }
        await game.ResolveAsync();

        Assert.Equal(players, cards.Select(card => card.Controller));
    }

    [Fact]
    [ThreeSeatProof("Broadcast Takeover", 1, OpponentWordings.AnOpponent)]
    public async Task TheArtifactsOfBothOpponentsChangeHandsUntilCleanup()
    {
        using var game = new TestGame(carol: new());
        var bobCard = (Permanent)game.Place(game.Bob, "Mind Stone");
        var carolCard = (Permanent)game.Place(game.Carol!, "Ornithopter");
        var yours = (Permanent)game.Place(game.Alice, "Mind Stone");
        foreach (var card in new[] { bobCard, carolCard, yours }) card.Tap();
        await Cast(game, "Broadcast Takeover", "2RRR");
        await game.ResolveAsync();

        foreach (var card in new[] { bobCard, carolCard })
        {
            Assert.Same(game.Alice, card.Controller);
            Assert.False(card.IsTapped);
            Assert.True(card.HasEffectiveKeyword("Haste"));
        }
        Assert.True(yours.IsTapped);
        Assert.False(yours.HasEffectiveKeyword("Haste"));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Bob, bobCard.Controller);
        Assert.Same(game.Carol, carolCard.Controller);
    }

    [Fact]
    [ThreeSeatProof("Sky Swallower", 2, OpponentWordings.TargetOpponent)]
    public async Task OnlyTheChosenOpponentReceivesTheOtherPermanents()
    {
        using var game = new TestGame(carol: new());
        var carol = game.Carol!;
        var given = game.Place(game.Alice, "Forest");
        var kept = game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([carol]);
        var source = await game.EnterAsync(game.Alice, "Sky Swallower");
        await game.ResolveAsync();

        Assert.Equal<object>([game.Bob, carol], Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.Same(carol, given.Controller);
        Assert.Same(game.Bob, kept.Controller);
        Assert.Same(game.Alice, source.Controller);
    }

    [Theory]
    [ThreeSeatCase("Reins of Power", 1, OpponentWordings.TargetOpponent, "2UU", true)]
    [ThreeSeatCase("Reins of Power", 1, OpponentWordings.AnOpponent, "2UU", false)]
    [ThreeSeatCase("Twist Allegiance", 1, OpponentWordings.TargetOpponent, "6R", true)]
    public async Task OnlyTheNamedOpponentTradesCreatures(string name, string mana, bool sendACreature)
    {
        using var game = new TestGame(carol: new());
        var carol = game.Carol!;
        var fromAlice = sendACreature ? (Permanent)game.Place(game.Alice, "Grizzly Bears") : null;
        var fromCarol = (Permanent)game.Place(carol, "Craw Wurm");
        var bystander = (Permanent)game.Place(game.Bob, "Hill Giant");
        fromAlice?.Tap();
        fromCarol.Tap();
        bystander.Tap();
        game.Script(game.Alice).QueueTargets([carol]);
        await Cast(game, name, mana);
        await game.ResolveAsync();

        Assert.Same(game.Alice, fromCarol.Controller);
        Assert.False(fromCarol.IsTapped);
        Assert.True(fromCarol.HasEffectiveKeyword("Haste"));
        Assert.Same(game.Bob, bystander.Controller);
        Assert.True(bystander.IsTapped);
        Assert.False(bystander.HasEffectiveKeyword("Haste"));
        if (fromAlice is not null)
        {
            Assert.Same(carol, fromAlice.Controller);
            Assert.False(fromAlice.IsTapped);
            Assert.True(fromAlice.HasEffectiveKeyword("Haste"));
        }
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(carol, fromCarol.Controller);
        if (fromAlice is not null) Assert.Same(game.Alice, fromAlice.Controller);
    }

    [Fact]
    public async Task ATriggerCopyAndItsForkKeepTheSeatBindingsAfterTheSourceLeaves()
    {
        using var game = new TestGame(carol: new());
        var carol = game.Carol!;
        var yours = game.Place(game.Alice, "Grizzly Bears");
        var bobs = game.Place(game.Bob, "Grizzly Bears");
        var carols = game.Place(carol, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([bobs]);
        game.Script(game.Alice).QueueTargets([carols]);
        var source = await game.EnterAsync(game.Alice, "Molten Primordial");
        var services = game.Services;
        await services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        var original = Assert.IsType<StackEntry>(Assert.Single(services.Stack.TargetableEntries()));
        game.Leave(source, ZoneType.Exile);

        // CR 707.10c: Bob can pick Alice's creature for the position that previously named Bob.
        var script = game.Script(game.Bob);
        script.QueueTargetChoice(request =>
        {
            Assert.Same(yours, Assert.Single(request.LegalCandidates));
            return [yours];
        });
        script.QueueTargetChoice(request =>
        {
            Assert.Same(carols, Assert.Single(request.LegalCandidates));
            return [carols];
        });
        var copy = await OntoTheStack.CopyTriggeredModeAsync(services.Stack, original, game.Bob,
            services.EventBus, game.Context(), AgentDecisions.Of(script));
        Assert.NotNull(copy);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            services.Stack, services.TurnState, services.Cards);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        // The copy took both. The original has lost its Carol slot and keeps no claim over Alice's creature.
        Assert.Same(fork.Game.Players[1], fork.State.CardMap[yours.InstanceId].Controller);
        Assert.Same(fork.Game.Players[0], fork.State.CardMap[bobs.InstanceId].Controller);
        Assert.Same(fork.Game.Players[1], fork.State.CardMap[carols.InstanceId].Controller);
        Assert.Same(game.Alice, yours.Controller);
        Assert.Same(game.Bob, bobs.Controller);
        Assert.Same(carol, carols.Controller);
    }

    private static async Task Cast(TestGame game, string name, string mana)
    {
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell));
    }
}
