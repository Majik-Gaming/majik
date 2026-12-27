using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class NamedCreatureTokensInAGameTests
{
    private const string Returned = "Tuktuk the Returned";

    private static TestGame CommanderGame(int seats)
    {
        var red = new TestSeat(Commanders: [RedCommander], Deck: ScenarioKit.Library);
        var black = new TestSeat(Commanders: ["Yargle, Glutton of Urborg"], Deck: ScenarioKit.Library);
        return new TestGame(red, black, seats == 4 ? red : null, format: GameFormat.Commander, dave: seats == 4 ? red : null);
    }

    /// <summary>CR 603.4, 903.3d. "Your commander" is the ability controller's own, under their control, both as the step
    /// begins and as the ability resolves.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LieutenantAsksForItsControllersOwnCommanderTwice(int seats)
    {
        using var game = CommanderGame(seats);
        var mine = (Permanent)game.CommandersOf(game.Alice)[0];
        var theirs = (Permanent)game.CommandersOf(game.Bob)[0];
        var source = (Permanent)game.Enter(game.Alice, Apprentice);
        game.SetTurn(game.Alice);

        game.Enter(game.Bob, theirs);
        game.Services.Effects.Register(ControlEffects.Gain(theirs, game.Alice));
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Same(game.Alice, theirs.Controller);
        Assert.Empty(Tokens(game.Alice));

        game.Enter(game.Alice, mine);
        var stolen = ControlEffects.Gain(mine, game.Bob);
        game.Services.Effects.Register(stolen);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Same(game.Bob, mine.Controller);
        Assert.Empty(Tokens(game.Alice));

        game.Services.Effects.Unregister(stolen);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Single(Tokens(game.Alice));

        var removal = game.Place(game.Bob, "Swords to Plowshares", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Bob).QueueTargets([mine]);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            game.AddMana(game.Bob, "W");
            return new PriorityAction.CastSpell(removal, []);
        });
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Equal(ZoneType.Command, mine.Zone);
        Assert.Single(Tokens(game.Alice));

        game.Enter(game.Alice, mine);
        game.SetTurn(game.Bob, turn: 2);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Single(Tokens(game.Alice));
        Assert.Empty(Tokens(game.Bob));

        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.Services.Effects.Register(ControlEffects.Gain(theirs, game.Bob));
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var token = Assert.Single(Tokens(game.Bob));
        Assert.Same(game.Bob, token.Owner);
        Assert.True(token.HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsAttackWithTheThopterTheTurnItIsMade(int seats, bool client)
    {
        using var game = CommanderGame(seats);
        game.Enter(game.Alice, game.CommandersOf(game.Alice)[0]);
        game.Enter(game.Alice, Apprentice);
        await game.ResolveAsync();
        foreach (var player in game.Players)
            game.SetAgent(player, client ? BotSeat.Create(player, "Midrange", seed: 1) : new HeuristicBotAgent());

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        Assert.True(Assert.Single(Tokens(game.Alice)).IsTapped);
    }

    /// <summary>CR 603.10a, 700.4, 707.2: exile is no death, the last controller makes the token, and whatever is a copy
    /// of Tuktuk as it dies has the ability.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TuktukExiledStolenAndCopied(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        await ScenarioKit.Cast(game, game.Bob, "Swords to Plowshares", "W", game.Enter(game.Alice, Tuktuk));
        await game.ResolveAsync();
        Assert.All(game.Players, player => Assert.Empty(Tokens(player)));

        ScenarioKit.Leave(game, ScenarioKit.Steal(game, game.Alice, game.Bob, Tuktuk));
        await game.ResolveAsync();
        Assert.Empty(Tokens(game.Alice));
        Assert.Equal(Returned, Assert.Single(Tokens(game.Bob)).Name);

        // The doubled token copies and the card are three legends of one name. Two die and make two tokens each.
        game.SetTurn(game.Alice);
        var original = game.Enter(game.Alice, Tuktuk);
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        var moved = game.Record<CardMovedEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Cackling Counterpart", "1UU", original);
        await game.ResolveAsync();
        Assert.Equal(4, moved.Count(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == Returned));
        Assert.Single(Tokens(game.Alice), token => token.Name == Returned);
        var kept = Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == Tuktuk);

        game.SetTurn(game.Bob, turn: 2);
        game.Script(game.Bob).OtherDeclarativeYesNoAnswer = static _ => true;
        game.Script(game.Bob).QueueFromPile(kept);
        var clone = await ScenarioKit.Cast(game, game.Bob, "Clone", "3U");
        await game.ResolveAsync();
        Assert.Equal([Tuktuk], CardNames.Of(clone));
        moved.Clear();
        game.Script(game.Bob).QueueChoice(options => [options[0]]);
        ScenarioKit.Leave(game, clone);
        await game.ResolveAsync();
        Assert.Single(moved, move => move.ToZone == ZoneType.Battlefield && move.Card.Name == Returned);
        Assert.Single(Tokens(game.Bob));
    }

    /// <summary>CR 101.4, 611.2c: a batch every player creates gives each player's token the haste.</summary>
    [Fact]
    public async Task EachPlayersBatchHasTheHaste()
    {
        using var game = new TestGame(carol: new());
        var effect = Read("create a 1/1 red Goblin creature token. It gains haste until end of turn") with { EachPlayer = true };
        var spell = CardDefinition.Sorcery("Token Witness", "{0}").Spell(static _ => { }, effect).Build();
        var card = game.Place(game.Alice, (Card)DefinitionBuild.Build(spell, game.Alice), ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        Assert.All(game.Players, player => Assert.True(Assert.Single(Tokens(player)).HasEffectiveKeyword("Haste")));
    }
}
