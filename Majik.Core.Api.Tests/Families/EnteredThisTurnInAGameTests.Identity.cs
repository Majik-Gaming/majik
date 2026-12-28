using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EnteredThisTurnInAGameTests
{
    [Fact]
    public async Task EntriesFollowIncarnationsThroughPhasingFlickerAndAFork()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        var older = (Permanent)game.Place(you, "Grizzly Bears");
        var delver = (Permanent)game.Place(you, "Delver of Secrets");
        var entrant = (Permanent)await game.EnterAsync(game.Players[^1], "Ornithopter");
        var token = TokenFactory.CreateCopies(older, you, 1, game.Services.Zones).Single();
        var ledger = game.Services.TurnState;
        var oldRef = older.Ref;

        using (game.Game.EnterScope())
        {
            PhaseGroups.Apply([older, entrant], []);
            PhaseGroups.Apply([], [older, entrant]);
            delver.MdfcState!.Transform();
        }
        Assert.Equal(oldRef, older.Ref);
        Assert.False(ledger.DidEnterThisTurn(older));
        Assert.False(ledger.DidEnterThisTurn(delver));
        Assert.True(ledger.DidEnterThisTurn(entrant));
        Assert.True(ledger.DidEnterThisTurn(token));

        game.Leave(older, ZoneType.Exile);
        game.MoveOntoBattlefield(you, older);
        Assert.NotEqual(oldRef, older.Ref);
        Assert.True(ledger.DidEnterThisTurn(older));
        Assert.False(ledger.DidEnterThisTurn(oldRef));

        var fork = SandboxGame.From(game.Players, new GameRandom(73), Agent, game.Services.Stack,
            ledger, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var copied = (Permanent)fork.State.CardMap[older.InstanceId];
        Assert.True(fork.Game.Services.TurnState.DidEnterThisTurn(copied));

        var restore = ledger.RememberForReversal();
        var afterFork = (Permanent)await game.EnterAsync(you, "Llanowar Elves");
        Assert.True(ledger.DidEnterThisTurn(afterFork));
        Assert.False(fork.Game.Services.TurnState.DidEnterThisTurn(afterFork.Ref));
        restore();
        Assert.False(ledger.DidEnterThisTurn(afterFork.Ref));
        Assert.True(ledger.DidEnterThisTurn(older));

        static ScriptedAgent Agent(Player _) => new() { PlainAnswers = true };
    }
}
