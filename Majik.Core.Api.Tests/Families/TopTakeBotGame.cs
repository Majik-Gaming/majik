using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("at four seats both bots pick from what the instruction shows")]
public sealed class TopTakeBotGame
{
    [Theory]
    [InlineData("Adventurous Impulse", "{G}", "Forest", true, 31)]
    [InlineData("Commune with Nature", "{G}", "Grizzly Bears", false, 71)]
    [InlineData("Grisly Salvage", "{B}{G}", "Grizzly Bears", true, 83)]
    public async Task ASeededTableUsesThePickAndKeepsPlaying(string name, string mana, string expected, bool client, int seed)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 16).ToArray());
        using var game = new TestGame(seat, seat, seat, seed, dave: seat);
        var you = game.Alice;
        foreach (var player in game.Players)
            game.SetAgent(player, client ? new BotPlayerAgent(player,
                new BotConfig("Default", Strategy: "heuristic", RandomSeed: seed, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());

        var lands = name == "Adventurous Impulse" ? 1 : 3;
        for (var i = 0; i < lands; i++) game.Place(you, "Forest");
        var library = (Zone)you.Zones.Library;
        var before = library.CardsView.ToArray();
        var expensive = game.Place(you, "Craw Wurm", ZoneType.Library);
        var cheap = game.Place(you, "Grizzly Bears", ZoneType.Library);
        var land = game.Place(you, "Forest", ZoneType.Library);
        library.ReorderLibraryTop([expensive, cheap, land, .. before]);
        var moves = game.Record<CardMovedEvent>();
        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();

        var taken = Assert.Single(moves, move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand);
        Assert.Equal(expected, taken.ArrivedCard.Name);
        await game.PlayOnAsync(you, turn: 1, lastTurn: 4);
        Assert.All(game.Players, player => Assert.False(player.HasLost));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASorcerySpeedLookFollowsAffordableSpells(bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var effect = new EffectDef.LookAndTakeToHand(3, new CostSpellFilter.Type(CardType.Creature));
        var frame = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}"), new CostDef.TapSelf()),
            default, effect, TimingDef.Sorcery);
        game.Place(you, (Permanent)DefinitionBuild.Build(
            CardDefinition.Artifact("Sorcery-Speed Look Fixture", "{1}").WithAbility(frame).Build(), you));
        game.Place(you, "Forest");
        game.Place(you, "Forest", ZoneType.Library);
        var picked = game.Place(you, "Grizzly Bears", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);
        IPlayerAgent bot = client ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.AddMana(you, "{2}");

        game.SetTurn(game.Players[^1], StepStateType.End);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.SetTurn(you, StepStateType.PreCombatMain, turn: 2);
        var spell = game.Place(you, "Memnite", ZoneType.Hand);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();

        var moves = game.Record<CardMovedEvent>();
        game.SetAgent(you, bot);
        var look = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, look));
        await game.ResolveAsync();
        Assert.Contains(moves, move => ReferenceEquals(move.Card, picked) && move.FromZone == ZoneType.Library
            && move.ToZone == ZoneType.Hand);
    }

    [Theory]
    [InlineData("Lupinflower Village", "Swamp", "{1}{W}", "Storm Crow", false)]
    [InlineData("Lupinflower Village", "Swamp", "{1}{W}", "Storm Crow", true)]
    [InlineData("Memorial to Unity", "Swamp", "{2}{G}", "Grizzly Bears", false)]
    [InlineData("Memorial to Unity", "Swamp", "{2}{G}", "Grizzly Bears", true)]
    public async Task AChoiceToSacrificeALandKeepsEnoughForTheMostExpensiveSpell(
        string name, string spareLand, string mana, string witness, bool client)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var land = (Permanent)game.Place(you, name);
        if (land.IsTapped) land.Untap();
        game.Place(you, "Craw Wurm", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, spareLand);
        var picked = game.Place(you, witness, ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);
        IPlayerAgent bot = client ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.SetTurn(game.Players[^1], StepStateType.End);
        game.AddMana(you, mana);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.Place(you, spareLand);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.Place(you, spareLand);
        var activation = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(land, activation.Ability.Source);
        Assert.True(await game.ActAsync(you, activation));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(ZoneType.Hand, picked.Zone);
    }

    [Fact]
    public void AValuablePaidLookWaitsForTheTurnBeforeTheBots()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var source = game.Place(you, "Monumental Henge");
        game.Place(you, "Forest", ZoneType.Library);
        game.Place(you, "Memnite", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);
        var look = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        game.SetTurn(you, StepStateType.PreCombatMain);
        Assert.False(LibraryActivationPolicy.WorthActivating(game.Context(you), look));
        game.SetTurn(game.Carol, StepStateType.End);
        Assert.False(LibraryActivationPolicy.WorthActivating(game.Context(you), look));
        game.SetTurn(game.Players[^1], StepStateType.End);
        Assert.True(LibraryActivationPolicy.WorthActivating(game.Context(you), look));
    }
}
