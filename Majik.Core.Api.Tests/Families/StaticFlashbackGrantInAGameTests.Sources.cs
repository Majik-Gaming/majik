using Majik.Core.Cards;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticFlashbackGrantInAGameTests
{
    [Fact]
    public void AFaceDownSourceGrantsNothing()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        var source = (Permanent)game.Enter(you, Lier);
        var card = game.Place(you, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{1}{W}");
        Assert.Single(Offers(game, you, card));
        source.MarkFaceDown();
        Assert.Empty(Offers(game, you, card));
    }

    [Fact]
    public async Task ACreatureEnteringAsACopyGrantsItsOwnControllerUntilACageForbidsTheCast()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        game.Enter(game.Carol, Lier);
        var card = game.Place(you, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{1}{W}");
        Assert.Empty(Offers(game, you, card));
        game.SetAgent(you, new ScriptedAgent { PlainAnswers = true });
        await game.EnterAsync(you, "Clone");
        Assert.Single(Offers(game, you, card));

        var cage = game.Enter(game.Bob, "Grafdigger's Cage");
        Assert.Empty(Offers(game, you, card));
        game.Leave(cage, ZoneType.Exile);
        Assert.Single(Offers(game, you, card));
    }

    [Fact]
    public async Task AnOmenCastWithFlashbackIsExiledInsteadOfShuffledAway()
    {
        using var game = NewGame(2);
        var you = game.Alice;
        game.Enter(you, Lier);
        var card = game.Place(you, "Stormshriek Feral // Flush Out", ZoneType.Graveyard);
        game.AddMana(you, "{1}{R}");
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, card))));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, card.Zone);
    }

    [Fact]
    public async Task LierStopsACounterspellAndNotAReturnToHand()
    {
        using var game = NewGame(4);
        game.Enter(game.Alice, Lier);
        var hand = game.Place(game.Carol, Instant, ZoneType.Hand);
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        var venser = game.Place(game.Bob, "Venser, Shaper Savant", ZoneType.Hand);
        game.AddMana(game.Carol, "{1}{W}");
        game.AddMana(game.Bob, "{2}{U}{U}{U}{U}");
        Assert.True(await game.CastAsync(game.Carol, hand));
        var spell = game.Services.Stack.Top!;
        game.Script(game.Bob).QueueTargets([spell]);
        Assert.True(await game.CastAsync(game.Bob, venser));
        Assert.True(await game.CastAsync(game.Bob, counter, spell));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, hand.Zone);
        Assert.Equal(20, game.Carol.LifeTotal);
    }

    [Fact]
    public async Task AForkWithTheReducedCastOnTheStackKeepsItsExileAndTheTurnsGrant()
    {
        using var game = NewGame(4);
        var you = game.Alice;
        game.Enter(you, Return);
        game.Enter(you, "Goblin Electromancer");
        var card = game.Place(you, Sorcery, ZoneType.Graveyard);
        game.Place(you, Instant, ZoneType.Graveyard);
        game.AddMana(you, "{1}{U}");
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, you, card))));
        Assert.True(you.ManaPool.IsEmpty);

        var fork = Fork(game.Game);
        var owner = fork.Game.PlayersAsSetUp[0];
        Assert.Same(owner, fork.Game.Services.Effects.ActivePlayer);
        fork.Driver.SetPosition(owner, 1, StepStateType.PreCombatMain);
        using (fork.Game.EnterScope())
        {
            var waiting = Assert.IsAssignableFrom<Card>(Assert.Single(owner.Zones.Graveyard.CardsView));
            Assert.Single(CastOptions.Granted(waiting, owner, fork.Driver.ContextFor(owner)));
            Assert.True(Assert.IsType<Spells.Spell>(fork.Game.Services.Stack.Top).ExileWhenLeavesStack);
        }
        Assert.Equal(ZoneType.Stack, card.Zone);
    }
}
