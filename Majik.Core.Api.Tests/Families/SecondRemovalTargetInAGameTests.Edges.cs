using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SecondRemovalTargetInAGameTests
{
    [Theory]
    [InlineData(Dust, false)]
    [InlineData(Dust, true)]
    [InlineData(Crush, false)]
    [InlineData(Crush, true)]
    public async Task ABotDoesNotSpendItOnItsOwnPermanents(string name, bool clientBot)
    {
        using var game = Table(2);
        game.SetTurn(game.Alice);
        var anthem = game.Place(game.Alice, "Glorious Anthem");
        game.Place(game.Alice, "Ornithopter");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        PlaceLands(game, "Forest", "Plains", "Plains", "Plains", "Plains");
        var bot = Bot(game, clientBot);
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        var theirs = game.Place(game.Bob, "Bident of Thassa");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(spell, cast.Card);
        game.SetAgent(game.Alice, bot);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.NotEqual(ZoneType.Battlefield, theirs.Zone);
        Assert.Equal(ZoneType.Battlefield, anthem.Zone);
    }

    // Off the main phase the second permanent would stay, so a quiet turn is no time for the spell.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotKeepsTheSecondExileForItsMainPhase(bool clientBot)
    {
        using var game = Table(2);
        game.SetTurn(game.Bob, StepStateType.End);
        var first = game.Place(game.Bob, "Bident of Thassa");
        var spell = game.Place(game.Alice, Dust, ZoneType.Hand);
        PlaceLands(game, "Plains", "Plains", "Plains", "Plains");
        var definition = game.Context(game.Alice).SpellDefinitions!.Invoke(spell, game.Alice)!;
        Assert.False(CastJudge.WaitsForOwnMainBonus(game.Context(game.Alice), spell, definition));

        var second = game.Place(game.Bob, "Glorious Anthem");
        Assert.True(CastJudge.WaitsForOwnMainBonus(game.Context(game.Alice), spell, definition));
        var bot = Bot(game, clientBot);
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        game.SetTurn(game.Alice);
        game.SetAgent(game.Alice, bot);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, first.Zone);
        Assert.Equal(ZoneType.Exile, second.Zone);
    }

    // CR 704.3: nothing is put into a graveyard between the two sentences, so the Aura is still there to exile.
    [Fact]
    public async Task TheAuraOnTheFirstTargetCanBeTheSecond()
    {
        using var game = Table(2);
        game.SetTurn(game.Bob);
        var host = game.Place(game.Bob, "Ornithopter");
        var aura = game.Place(game.Bob, "Pacifism", ZoneType.Hand);
        game.AddMana(game.Bob, "WC");
        Assert.True(await game.CastAsync(game.Bob, aura, host));
        await game.ResolveAsync();

        game.SetTurn(game.Alice);
        game.Script(game.Alice).OtherOptionalAnswer = () => true;
        Assert.True(await game.CastAsync(game.Alice, PutDust(game), host, aura));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, host.Zone);
        Assert.Equal(ZoneType.Exile, aura.Zone);
    }

    // CR 400.7, 608.2b: the object that came back is not the target; the other target is still handled.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATargetThatLeftAndReturnedStays(bool blinkFirst)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var first = game.Place(game.Bob, "Mind Stone");
        var second = game.Place(game.Carol, "Glorious Anthem");
        game.Script(game.Alice).OtherOptionalAnswer = () => true;
        Assert.True(await game.CastAsync(game.Alice, PutDust(game), first, second));
        var blinked = blinkFirst ? first : second;
        game.Leave(blinked, ZoneType.Exile);
        game.Enter(blinkFirst ? game.Bob : game.Carol, blinked);
        await game.ResolveAsync();
        Assert.Equal(blinkFirst ? ZoneType.Battlefield : ZoneType.Exile, first.Zone);
        Assert.Equal(blinkFirst ? ZoneType.Exile : ZoneType.Battlefield, second.Zone);
    }

    // CR 115.7b: one target of the spell becomes Spellskite; the other keeps its place and its instruction.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SpellskiteTakesEitherPlace(bool secondPlace)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var first = game.Place(game.Carol, "Mind Stone");
        var second = game.Place(game.Carol, "Glorious Anthem");
        var skite = (Permanent)game.Place(game.Bob, "Spellskite");
        game.Script(game.Alice).OtherOptionalAnswer = () => true;
        Assert.True(await game.CastAsync(game.Alice, PutDust(game), first, second));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        game.AddMana(game.Bob, "U");
        game.Script(game.Bob).QueueMode(secondPlace ? 1 : 0);
        Assert.True(await game.ActivateAsync(game.Bob, skite.Abilities.OfType<IActivatedAbility>().Single(), spell));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, skite.Zone);
        Assert.Equal(secondPlace ? ZoneType.Exile : ZoneType.Battlefield, first.Zone);
        Assert.Equal(secondPlace ? ZoneType.Battlefield : ZoneType.Exile, second.Zone);
    }

    // CR 702.12b: the indestructible one stays. The caster's own artifact is a legal first target.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RelicCrushOnTheCastersOwnAndAnIndestructible(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Bob, StepStateType.End);
        var own = game.Place(game.Alice, "Mind Stone");
        var citadel = game.Place(game.Bob, "Darksteel Citadel");
        var spell = game.Place(game.Alice, Crush, ZoneType.Hand);
        game.AddMana(game.Alice, "GCCCC");
        Assert.True(await game.CastAsync(game.Alice, spell, own, citadel));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, own.Zone);
        Assert.Equal(ZoneType.Battlefield, citadel.Zone);
    }

    // The engine's bot counts the lands it could tap, not mana already in its pool.
    private static void PlaceLands(TestGame game, params string[] lands)
    {
        foreach (var land in lands) game.Place(game.Alice, land);
    }

    private static IPlayerAgent Bot(TestGame game, bool clientBot) =>
        clientBot ? BotSeat.Create(game.Alice, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent();
}
