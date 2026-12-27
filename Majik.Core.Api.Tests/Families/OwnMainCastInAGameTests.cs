using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OwnMainCastInAGameTests
{
    private const string Fixture = "Fixture Main Phase Branch";

    [Theory]
    [InlineData(2, true, StepStateType.PreCombatMain, true)]
    [InlineData(4, true, StepStateType.PostCombatMain, true)]
    [InlineData(4, true, StepStateType.Upkeep, false)]
    [InlineData(2, false, StepStateType.PreCombatMain, false)]
    public async Task ResolutionUsesTheCastingMoment(int seats, bool ownTurn, StepStateType step, bool main)
    {
        using var game = Table(seats);
        var source = Place(game);
        game.SetTurn(ownTurn ? game.Alice : game.Bob, step);
        game.PushSpell(game.Bob, new Instant("Fixture Underneath", ""));
        Assert.True(await game.CastAsync(game.Alice, source));

        game.SetTurn(game.Alice, main ? StepStateType.End : StepStateType.PreCombatMain);
        await game.ResolveAsync();

        Assert.Equal(main ? 23 : 21, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(ZoneType.Library, false, true)]
    [InlineData(ZoneType.Graveyard, false, true)]
    [InlineData(ZoneType.Exile, false, true)]
    [InlineData(ZoneType.Exile, true, true)]
    [InlineData(ZoneType.Exile, true, false)]
    public async Task TheSuccessfulCastSetsTheFactEvenWhenFreeOrCastingACardCopy(ZoneType from, bool cardCopy, bool main)
    {
        using var game = Table(4);
        var source = Place(game, from, "{4}");
        source.IsCardCopy = cardCopy;
        game.SetTurn(main ? game.Alice : game.Bob);
        bool? committed = null;
        string? reason = null;
        game.PushSpell(game.Bob, new Instant("Fixture Permission", ""), Effect.WithContext("Cast the card",
            async context =>
            {
                using var showing = from == ZoneType.Library
                    ? HiddenZoneReveals.Show([source], ZoneType.Library) : null;
                var permission = EffectCast.WithoutPaying();
                if (showing is not null)
                    permission = permission.ForLibrarySelection(showing).ForRevealedLibraryObject(source.Ref);
                reason = context.Game!.WhyNotCastWhileResolving!(game.Alice, source, permission);
                committed = await context.Game.CastWhileResolving!(game.Alice, source, permission, context.Ct);
            }));

        await game.ResolveAsync();

        Assert.True(committed == true, reason ?? $"The cast did not commit. Card zone: {source.Zone}.");
        Assert.Equal(main ? 23 : 21, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task AStackCopyNeverUsesTheOriginalCastStamp(int seats, bool otherController)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var source = Place(game);
        Assert.True(await game.CastAsync(game.Alice, source));
        var controller = otherController ? game.Bob : game.Alice;
        using (game.Game.EnterScope())
        {
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, controller);
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
        }

        Assert.Equal(21, controller.LifeTotal);
        await game.ResolveAsync();
        Assert.Equal(otherController ? 23 : 24, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task AChangedControllerWasNotTheCaster()
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var source = Place(game);
        Assert.True(await game.CastAsync(game.Alice, source));

        using (game.Game.EnterScope())
        {
            var original = Assert.IsType<Spell>(game.Services.Stack.Pop());
            var stolen = new Spell(source, game.Bob, effects: original.Effects)
            {
                SourceObject = original.SourceObject,
            };
            OntoTheStack.Put(game.Services.Stack, stolen, events: null);
        }

        await game.ResolveAsync();
        Assert.Equal(21, game.Bob.LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task CancellingPaymentLeavesTheNextCastToRecordItsOwnMoment()
    {
        using var game = Table(2);
        game.SetTurn(game.Alice);
        var source = Place(game, cost: "{G}");
        game.Place(game.Alice, "Forest");
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);
        await Assert.ThrowsAsync<CastCancelledException>(() => game.CastAsync(game.Alice, source));
        Assert.Equal(ZoneType.Hand, source.Zone);
        Assert.Null(source.CasterSeatId);
        Assert.True(game.Services.Stack.IsEmpty);

        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);

        using (game.Game.EnterScope()) game.Services.Zones.MoveCardTo(source, ZoneType.Hand);
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();
        Assert.Equal(24, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task AStackedCastForksWithItsOwnStamp(int seats, bool main)
    {
        using var game = Table(seats);
        var source = Place(game);
        game.SetTurn(game.Alice, main ? StepStateType.PreCombatMain : StepStateType.Upkeep);
        Assert.True(await game.CastAsync(game.Alice, source));

        var fork = SandboxGame.From(game.Players, new GameRandom(70), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            await fork.Driver.PriorityRoundAsync();
            Assert.Equal(main ? 23 : 21, fork.State.PlayerFor(game.Alice).LifeTotal);
        }

        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Stack, source.Zone);
        await game.ResolveAsync();
        Assert.Equal(main ? 23 : 21, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task ARealAdditionalMainPhaseQualifies()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]));
        var source = Place(game);
        var phases = game.Services.Registries.AdditionalCombats;
        phases.EnqueueAdditional(followedByMainPhase: true);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.Equal(PhaseStateType.PostCombatMain, phases.AddedPhase);
            return new PriorityAction.CastSpell(source, []);
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(23, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsWaitForTheUpgradeInQuietPriorityAndCastInMain(bool shipped)
    {
        using var game = Table(2);
        var source = Place(game);
        var bot = shipped ? Majik.Bot.BotSeat.Create(game.Alice, Majik.Bot.BotSeat.ConfigFor("fixture", 1))
            : (IPlayerAgent)new HeuristicBotAgent();
        game.SetTurn(game.Bob, StepStateType.End);
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        game.SetTurn(game.Alice);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(source, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.Equal(23, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseTheBaseEffectWhenAnOpposingSpellNeedsAResponse(bool shipped)
    {
        using var game = Table(2);
        var definition = CardDefinition.Instant(Fixture, "{0}").WithSpell(new SpellDef(Seq.Of(TargetSpec.Spell()),
            new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.CounterSpell(0),
                new EffectDef.IfCastDuringOwnMain(new EffectDef.GainLife(new QuantityDef.Fixed(3))))))).Build();
        var source = game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var bot = shipped ? Majik.Bot.BotSeat.Create(game.Alice, Majik.Bot.BotSeat.ConfigFor("fixture", 1))
            : (IPlayerAgent)new HeuristicBotAgent();
        game.SetTurn(game.Bob);
        var resolved = false;
        var threat = game.PushSpell(game.Bob, new Instant("Fixture Threat", ""),
            new Effect("The opposing spell resolved", () => resolved = true));
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(source, cast.Card);
        Assert.True(await game.CastAsync(game.Alice, cast.Card, threat));
        await game.ResolveAsync();
        Assert.False(resolved);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, threat.Card.Zone);
    }

    private static TestGame Table(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        return new TestGame();
    }

    private static Card Place(TestGame game, ZoneType zone = ZoneType.Hand, string cost = "{0}") =>
        game.Place(game.Alice, (Card)DefinitionBuild.Build(Definition(Fixture, cost), game.Alice), zone);

    private static CardDefinition Definition(string name, string cost) =>
        CardDefinition.Instant(name, cost).WithSpell(new SpellDef(default, new EffectDef.IfCastDuringOwnMain(
            new EffectDef.GainLife(new QuantityDef.Fixed(3)),
            new EffectDef.GainLife(new QuantityDef.Fixed(1))))).Build();
}
