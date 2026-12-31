using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TimedTopPlayGame
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLandFromAbbotCanOnlyUseItsControllersRemainingLandDrop(bool usedLandDrop)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        if (usedLandDrop)
            Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(game.Place(you, "Mountain", ZoneType.Hand))));
        var forest = game.Place(you, "Forest", ZoneType.Library);
        var abbot = game.Place(you, "Abbot of Keral Keep", ZoneType.Hand);
        game.AddMana(you, "1R");
        Assert.True(await game.CastAsync(you, abbot));
        await game.ResolveAsync();
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, forest.Zone);
        Assert.Same(you, forest.RuntimeExileLandPlayAllowedPlayer);
        Assert.False(await game.ActAsync(game.Bob, new PriorityAction.PlayLand(forest)));
        Assert.Equal(!usedLandDrop, await game.ActAsync(you, new PriorityAction.PlayLand(forest)));
    }

    [Fact]
    public async Task AerialCaravanOpensItsWindowAfterPaying()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var caravan = (Permanent)game.Place(you, "Aerial Caravan");
        var forest = game.Place(you, "Forest", ZoneType.Library);
        var ability = Assert.Single(caravan.Abilities.OfType<ActivatedAbility>());
        game.AddMana(you, "1U");
        Assert.False(await game.ActivateAsync(you, ability));
        game.AddMana(you, "U");
        Assert.True(await game.ActivateAsync(you, ability));
        await game.ResolveAsync();
        Assert.Same(you, forest.RuntimeExileLandPlayAllowedPlayer);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(forest)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothAgentsChooseAnExiledLandTheyCanPlayAndUseItBeforeTheLandInHand(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var abilityDef = new ActivatedAbilityDef(default, default,
            new EffectDef.ExileTopForPlay(2) { ChooseOne = true }, TimingDef.AnyTime);
        var source = game.Place(you, (Card)DefinitionBuild.Build(
            CardDefinition.Artifact("Timed Play Fixture", "").WithAbility(abilityDef).Build(), you));
        var hand = game.Place(you, "Swamp", ZoneType.Hand);
        var vision = game.Place(you, "Ancestral Vision", ZoneType.Library);
        var land = game.Place(you, "Forest", ZoneType.Library);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        IPlayerAgent bot = client ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.SetTurn(you, StepStateType.End);
        Assert.False(LibraryActivationPolicy.WorthActivating(game.Context(you), ability));
        game.SetTurn(you, StepStateType.PreCombatMain);
        Assert.True(await game.ActivateAsync(you, ability));
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack,
            player => player == you ? bot : game.Script(player), game.Context(you));

        Assert.Null(vision.RuntimeExileCastAllowedCaster);
        Assert.Same(you, land.RuntimeExileLandPlayAllowedPlayer);
        var play = Assert.IsType<PriorityAction.PlayLand>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(land, play.Land);
        Assert.True(await game.ActAsync(you, play));
        Assert.Equal(ZoneType.Hand, hand.Zone);
    }

    // CR 608.2h: the number counts the cards its controller owns in exile, so it would grow with each card exiled.
    [Fact]
    public async Task TheNumberIsReadBeforeAnyCardMovesAndAnEarlierCardOfTheNameStaysShut()
    {
        using var game = new TestGame(alice: new(Deck: [.. Enumerable.Repeat("Forest", 6)]));
        var you = game.Alice;
        var earlier = Enumerable.Range(0, 2).Select(_ => (Card)game.Place(you, "Forest", ZoneType.Exile)).ToArray();
        var owned = Quantity.Count(Selector.CardsIn(ZoneType.Exile, ObjectFilter.OwnedByYou));
        var source = game.Place(you, (Card)DefinitionBuild.Build(CardDefinition.Artifact("Timed Play Fixture", "")
            .WithAbility(new ActivatedAbilityDef(default, default,
                new EffectDef.ExileTopForPlay(new QuantityDef.InView(owned)), TimingDef.AnyTime)).Build(), you));
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var library = you.Zones.Library.CardsView.Cast<Card>().ToArray();
        game.SetTurn(you);
        Assert.True(await game.ActivateAsync(you, ability));
        await game.ResolveAsync();

        Assert.Equal(library[2..], you.Zones.Library.CardsView);
        Assert.All(library[..2], card => Assert.Same(you, card.RuntimeExileLandPlayAllowedPlayer));
        Assert.All(earlier, card => Assert.Null(card.RuntimeExileLandPlayAllowedPlayer));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothAgentsPayForAnnouncedXAndPlayACardItExiles(bool client)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Mountain", "Island", "Forest", "Mountain", "Island", "Forest"]));
        var you = game.Alice;
        game.SetTurn(you);
        var spell = game.Place(you, "Commune with Lava", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Mountain");
        IPlayerAgent bot = client ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        var x = Assert.IsType<int>(Assert.IsAssignableFrom<ISpell>(game.Services.Stack.Top).ChosenX);
        Assert.InRange(x, 1, 2);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        var exiled = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile).ToArray();
        Assert.Equal(x, exiled.Length);
        var played = Assert.Single(moves, move => move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Battlefield);
        Assert.Contains(exiled, move => move.ArrivedCard == played.Card);
    }

    [Theory]
    [InlineData("self-entry", "When this creature enters")]
    [InlineData("self-cast", "When you cast this spell")]
    [InlineData("each-step", "At the beginning of each combat")]
    public Task ControllerOnlyInstructionWorksAcrossEvents(string on, string head) =>
        new TriggerProductInAGameTests().EachEventMakesTheInstructionHappenOnce(on, head,
            "exile-top-choose-play", TimedTopPlayInstructionGame.Example);

    [Fact]
    public async Task AReplacementThatExilesTheSameCardDoesNotGrantPermission()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        var spell = game.Place(game.Alice, "Reckless Impulse", ZoneType.Hand);
        var zones = game.Services.Zones;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == forest && move.ToZone == ZoneType.Exile, (_, _) => null,
            async (_, _, context) =>
            {
                await zones.MoveCardToAsync(forest, ZoneType.Exile, context);
                return null;
            }, oneShot: true)
        {
            ExistingMoveContributionClaim = (_, card) => card == forest,
        });

        game.AddMana(game.Alice, "1R");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, forest.Zone);
        Assert.Null(forest.RuntimeExileLandPlayAllowedPlayer);
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest)));
    }
}
