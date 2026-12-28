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

    // A board is walked after every resolution whatever the tokens are, so the bound is on what the ability adds: little
    // to a plain token's creation, and to an offer no more than a printed creature with the same ability costs.
    [Fact]
    public void TokensWithAnAbilityCostWhatPlainTokensAndPrintedAbilitiesDo()
    {
        var with = Assert.IsType<EffectDef.CreateCreatureTokens>(Read(Line)!.Effect);
        var plain = with with { Abilities = default };
        const int creationSample = 4;
        const int slotBytesPerToken = 8_000; // 5,240 measured; a short pass is usually free of collections.
        TestGame? withGame = null;
        try
        {
            // A larger creation batch can require a collection even without contention.
            AllocationMeasurement.Samples Creation(EffectDef.CreateCreatureTokens tokens)
            {
                Permanent[] sources = [];
                return AllocationMeasurement.MeasureBytes(
                    () => MakeTokens(withGame!, sources),
                    beforeEachPass: () =>
                    {
                        withGame?.Dispose();
                        withGame = new TestGame();
                        sources = Stage(withGame, tokens, creationSample);
                        // A collection during the setup clears weak caches; fill them again outside the sample.
                        using var spare = new TestGame();
                        MakeTokens(spare, Stage(spare, tokens, 1));
                    });
            }

            var plainBytes = Creation(plain).ForGrowthBaseline("Creating four plain Dragon tokens.");
            var withBytes = Creation(with).AtMost(plainBytes + slotBytesPerToken * creationSample,
                $"Creating four Dragon tokens with their ability against {plainBytes:N0} bytes for plain ones.");

            Assert.Equal(creationSample, Dragons(withGame!.Alice).Count());
            MakeTokens(withGame, Stage(withGame, with, 100 - creationSample));
            Assert.Equal(100, Dragons(withGame.Alice).Count());
            using var plainGame = new TestGame();
            MakeTokens(plainGame, Stage(plainGame, plain, 100));
            Assert.Equal(100, Dragons(plainGame.Alice).Count());

            using var printedGame = new TestGame();
            printedGame.SetTurn(printedGame.Alice);
            for (var i = 0; i < 100; i++)
            {
                printedGame.Place(printedGame.Alice, "Shivan Dragon");
                printedGame.Place(printedGame.Alice, "Grizzly Bears", ZoneType.Graveyard);
            }
            foreach (var game in new[] { withGame, plainGame, printedGame }) game.AddMana(game.Alice, "R");

            var (printedSamples, tokenSamples) = AllocationMeasurement.MeasurePairedBytes(
                () => Offer(printedGame), () => Offer(withGame));
            var printedOffer = printedSamples.ForGrowthBaseline("The offer of 100 printed Dragons.");
            var tokenOffer = tokenSamples.AtMost(printedOffer * 110 / 100,
                $"The offer of 100 Dragon tokens against {printedOffer:N0} bytes for printed ones.");
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"create {creationSample} tokens: {withBytes} bytes, plain {plainBytes} bytes; offers: tokens {tokenOffer} bytes, printed {printedOffer} bytes"));
            Assert.Equal(100, Offer(withGame));
            Assert.Equal(100, Offer(printedGame));
            Assert.Equal(0, Offer(plainGame));
        }
        finally
        {
            withGame?.Dispose();
        }
    }

    private static int Offer(TestGame game) =>
        PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects).ActivatableAbilities.Count;

    private static Permanent[] Stage(TestGame game, EffectDef.CreateCreatureTokens tokens, int count)
    {
        game.SetTurn(game.Alice);
        var definition = CardDefinition.Creature("Cost witness", "", 0, 2)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf("this creature"), tokens)).Build();
        return Enumerable.Range(0, count).Select(_ =>
            (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice))).ToArray();
    }

    private static void MakeTokens(TestGame game, Permanent[] sources)
    {
        DiesDrawProof.Kill(game, sources);
        var resolution = game.ResolveAsync();
        if (!resolution.IsCompleted) throw new InvalidOperationException("Token creation suspended during an allocation sample.");
        resolution.Sync();
    }
}
