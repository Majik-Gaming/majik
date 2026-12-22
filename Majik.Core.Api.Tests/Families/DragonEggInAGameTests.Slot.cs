using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

// The slot holds a triggered ability as well as an activated one, and the token that trigger makes can have an ability of
// its own. No card is generated with that shape yet, so these games play a definition written here.
public sealed partial class DragonEggInAGameTests
{
    private const string EggToken = "Egg Token";

    /// <summary>"When this creature dies, create a 0/2 red Egg with 'When this token dies, create [Dragon Egg's Dragon].'"</summary>
    private static Permanent Nest(TestGame game, Player owner)
    {
        var dragon = Assert.IsType<EffectDef.CreateCreatureTokens>(Read(Line)!.Effect);
        var egg = new EffectDef.CreateCreatureTokens(QuantityDef.Of(1), 0, 2, ManaColor.Red, Seq.Of(CardSubtype.Egg), default)
        {
            Abilities = Seq.Of<FrameDef>(new TriggeredAbilityDef(new TriggerDef.DiesSelf("this token"), dragon)),
        };
        var definition = CardDefinition.Creature("Nest witness", "", 0, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf("this creature"), egg)).Build();
        var nest = (Permanent)DefinitionBuild.Build(definition, owner);
        game.Place(owner, nest);
        return nest;
    }

    private static IEnumerable<Permanent> Eggs(Player seat) =>
        seat.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.Name == EggToken);

    private static async Task<Permanent> EggOf(TestGame game, Player owner)
    {
        DiesDrawProof.Kill(game, Nest(game, owner));
        await game.ResolveAsync();
        return Assert.Single(Eggs(owner));
    }

    // CR 111.3, 603.6c, 603.3a: at four seats the token's last controller gets the inner token.
    [Fact]
    public async Task ATokensOwnDeathTriggerMakesATokenWithAnAbilityForItsLastController()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var dave = game.Players[3];
        var egg = await EggOf(game, game.Alice);
        Assert.Equal((0, 2), Stats(egg));
        egg.ChangeController(dave);
        DiesDrawProof.Kill(game, egg);
        await game.ResolveAsync();

        var dragon = Assert.Single(Dragons(dave));
        foreach (var seat in new[] { game.Alice, game.Bob, game.Carol }) Assert.Empty(Dragons(seat));
        await Activate(game, dave, dragon);
        Assert.Equal((3, 2), Stats(dragon));
    }

    // CR 614.1a, 707.2: a doubler applies at each level, and each copy has a trigger of its own.
    [Fact]
    public async Task DoubledAndCopiedTokensEachHaveTheirOwnTrigger()
    {
        using var game = new TestGame();
        var egg = await EggOf(game, game.Alice);
        var copy = Assert.Single(TokenFactory.CreateCopies(egg, game.Bob, zones: game.Services.Zones));
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, bears, egg);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");

        DiesDrawProof.Kill(game, copy, bears);
        await game.ResolveAsync();
        Assert.Equal(2, Dragons(game.Bob).Count());
        Assert.Empty(Dragons(game.Alice));

        DiesDrawProof.Kill(game, egg);
        await game.ResolveAsync();
        Assert.Equal(2, Dragons(game.Alice).Count());
    }

    // CR 603.10a, 613.1f: a death looks back, and the token had no ability as it left.
    [Fact]
    public async Task ATokenThatLostItsAbilitiesDoesNotTriggerAsItDies()
    {
        using var game = new TestGame();
        var egg = await EggOf(game, game.Alice);
        game.Services.Effects.Register(AbilityEffects.LoseAll(egg));
        DiesDrawProof.Kill(game, egg);
        await game.ResolveAsync();
        Assert.Empty(Dragons(game.Alice));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AForkCarriesTheTokensOwnTrigger(bool waiting)
    {
        using var live = new TestGame();
        live.SetTurn(live.Alice);
        var egg = await EggOf(live, live.Alice);
        if (waiting) DiesDrawProof.Kill(live, egg);
        var fork = SandboxGame.From(live.Players, new GameRandom(17), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        var you = fork.Game.Players[0];
        using (fork.UncheckedDriver.Open())
        {
            if (!waiting) fork.Game.Services.Zones.MoveCardsTo([new Majik.Core.Services.ZoneMove(Assert.Single(Eggs(you)), ZoneType.Graveyard)]);
            await fork.UncheckedDriver.PriorityRoundAsync();
        }

        Assert.Same(you, Pump(Assert.Single(Dragons(you))).Controller);
        Assert.Empty(Dragons(live.Alice));
        Assert.Equal(waiting ? 0 : 1, Eggs(live.Alice).Count());
    }

    // A board of 100 is walked after every resolution whatever the tokens are, so the bound is on what the ability adds: little
    // to a plain token's creation, and to an offer no more than a printed creature with the same ability costs.
    [Fact]
    public async Task OneHundredTokensWithAnAbilityCostWhatPlainTokensAndPrintedAbilitiesDo()
    {
        var with = Assert.IsType<EffectDef.CreateCreatureTokens>(Read(Line)!.Effect);
        var plain = with with { Abilities = default };
        await Cost(with, 10);
        await Cost(plain, 10);
        var tokens = await Cost(with, 100);
        var plainTokens = await Cost(plain, 100);

        using var game = new TestGame();
        game.SetTurn(game.Alice);
        for (var i = 0; i < 100; i++)
        {
            game.Place(game.Alice, "Shivan Dragon");
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        }
        var printed = Offer(game);

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"tokens {tokens}, plain {plainTokens}, printed {printed}"));
        Assert.Equal(100, tokens.Offered);
        Assert.Equal(100, printed.Offered);
        Assert.Equal(0, plainTokens.Offered);
        Assert.InRange(tokens.Create, 0, plainTokens.Create * 105 / 100);
        Assert.InRange(tokens.Offer, 0, printed.Bytes * 110 / 100);
    }

    private static (long Bytes, int Offered) Offer(TestGame game)
    {
        game.AddMana(game.Alice, "R");
        var context = game.Context(game.Alice);
        _ = PriorityLegalActions.Build(context, game.Services.Effects);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var offered = PriorityLegalActions.Build(context, game.Services.Effects).ActivatableAbilities.Count;
        return (GC.GetAllocatedBytesForCurrentThread() - before, offered);
    }

    // Sources die at once and leave one token each; then a priority window offers what the tokens have.
    private static async Task<(long Create, long Offer, int Offered)> Cost(EffectDef.CreateCreatureTokens tokens, int count)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var definition = CardDefinition.Creature("Cost witness", "", 0, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf("this creature"), tokens)).Build();
        var sources = Enumerable.Range(0, count).Select(_ =>
            (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice))).ToArray();
        var before = GC.GetAllocatedBytesForCurrentThread();
        DiesDrawProof.Kill(game, sources);
        await game.ResolveAsync();
        var created = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(count, Dragons(game.Alice).Count());

        var offer = Offer(game);
        return (created, offer.Bytes, offer.Offered);
    }
}
