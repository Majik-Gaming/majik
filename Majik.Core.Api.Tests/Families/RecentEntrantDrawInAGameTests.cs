using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(RecentEntrantDrawActivationFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class RecentEntrantDrawInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        await Play(name, 2);
        await Play(name, 4);
    });

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task RecentNontokenPermanentsCountForTheirCurrentController(int seats) => Play("Spock, Voice of Reason", seats);

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsDrawOnlyWhenThePresentEntrantsMakeItWorthwhile(int seats, bool clientBot)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, "Spock, Voice of Reason"));
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetTurn(you);
        game.Place(you, "Plains", ZoneType.Library);
        game.Place(you, "Island", ZoneType.Library);
        game.AddMana(you, "2");
        await game.EnterAsync(game.Players[^1], "Grizzly Bears");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        await game.EnterAsync(you, "Ornithopter");
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(ability, action.Ability);
        await game.EnterAsync(you, "Memnite");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    private static async Task Play(string name, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, name));
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        game.Place(you, "Hill Giant");
        var stolen = (Permanent)await game.EnterAsync(foe, "Grizzly Bears");
        var land = await game.EnterAsync(you, "Forest");
        var departed = (Permanent)await game.EnterAsync(you, "Air Elemental");
        var gifted = (Permanent)await game.EnterAsync(you, "Mind Stone");
        TokenFactory.CreateCopies(stolen, you, 1, game.Services.Zones);
        for (var i = 0; i < 5; i++) game.Place(you, "Forest", ZoneType.Library);
        game.AddMana(you, "2");

        Assert.True(await game.ActivateAsync(you, ability));
        game.Services.Effects.Register(ControlEffects.Gain(stolen, you));
        game.Services.Effects.Register(ControlEffects.Gain(gifted, foe));
        game.Leave(departed, ZoneType.Exile);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(2, you.Zones.Hand.Count);
        Assert.Empty(foe.Zones.Hand.CardsView);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }
}
