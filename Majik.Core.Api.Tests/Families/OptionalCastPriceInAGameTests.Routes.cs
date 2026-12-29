using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalCastPriceInAGameTests
{
    [Theory, InlineData(2), InlineData(4)]
    public async Task ACopyDoesNotBuyBackTheCounteredOriginal(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var capsize = game.Place(game.Alice, "Capsize", ZoneType.Hand);
        game.AddMana(game.Alice, "4UU");
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, capsize))));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);

        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Alice);
        Assert.True(Assert.IsType<Spell>(game.Services.Stack.Top).ManaSpent.IsEmpty);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, capsize.Zone);
        Assert.Equal(ZoneType.Hand, target.Zone);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task ABoughtBackFlashbackIsExiledWithoutAQuestion(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var capsize = game.Place(game.Alice, "Capsize", ZoneType.Graveyard);
        capsize.GrantRuntimeFlashback(PermittedCastPrice.ItsManaCost);
        game.AddMana(game.Alice, "4UU");
        game.Script(game.Alice).QueueTargets([target]);

        var way = PaidWay(game, capsize);
        Assert.IsType<FlashbackAlternativeCost>(way.Alternative);
        Assert.True(await game.ActAsync(game.Alice, Action(way)));
        await game.ResolveAsync();

        // CR 616.1, 702.34a: both orders end in exile, so there is nothing to ask.
        Assert.Empty(game.Script(game.Alice).ReplacementOrdersAsked);
        Assert.Equal(ZoneType.Exile, capsize.Zone);
        Assert.Equal(ZoneType.Hand, target.Zone);
    }

    [Theory, InlineData(2, 0), InlineData(2, 1), InlineData(4, 0), InlineData(4, 1)]
    public async Task TheCasterChoosesBetweenBuybackAndAnotherGraveyardReplacement(int seats, int first)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var capsize = game.Place(game.Alice, "Capsize", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == capsize && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Exile }, tag: "Exile"));
        game.AddMana(game.Alice, "4UU");
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueReplacementOrder(first);

        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, capsize))));
        await game.ResolveAsync();

        Assert.Equal(2, Assert.Single(game.Script(game.Alice).ReplacementOrdersAsked).Count);
        Assert.Equal(first == 0 ? ZoneType.Hand : ZoneType.Exile, capsize.Zone);
        Assert.Equal(ZoneType.Hand, target.Zone);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task EntwineBindsTheSamePermanentOnceForEachMode(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = Assert.IsAssignableFrom<Cards.Permanent>(game.Place(game.Bob, "Grizzly Bears"));
        var grip = game.Place(game.Alice, "Dream's Grip", ZoneType.Hand);
        game.AddMana(game.Alice, "1U");
        game.Script(game.Alice).QueueModes(1, 0);
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueTargets([target]);

        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, grip))));
        Assert.Equal(2, game.Script(game.Alice).TargetRequestsSeen.Count);
        Assert.Equal(new[] { target, target }, Assert.IsType<Spell>(game.Services.Stack.Top).ChosenTargets);
        await game.ResolveAsync();

        Assert.False(target.IsTapped);
        Assert.Equal(ZoneType.Graveyard, grip.Zone);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task AFreeCastStillPaysBuyback(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Capsize", "Forest", "Island"]));
        var target = game.Place(game.Bob, "Grizzly Bears");
        var elf = game.Place(game.Alice, "Bloodbraid Elf", ZoneType.Hand);
        game.AddMana(game.Alice, "5RG");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([target]);

        Assert.True(await game.CastAsync(game.Alice, elf));
        await game.ResolveAsync();

        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.Contains(game.Alice.Zones.Hand.GetCards(), card => card.Name == "Capsize");
        Assert.Equal(ZoneType.Hand, target.Zone);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task AForestCanMakeManaBeforeItIsSacrificedForBuyback(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var forest = game.Place(game.Alice, "Forest");
        var fog = game.Place(game.Alice, "Constant Mists", ZoneType.Hand);
        game.AddMana(game.Alice, "1");
        game.Script(game.Alice).QueueManaFrom(forest);

        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, fog))));
        Assert.Equal(ZoneType.Graveyard, forest.Zone);
        Assert.Equal(2, Assert.IsType<Spell>(game.Services.Stack.Top).ManaSpent.Total);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, fog.Zone);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task PaidSacrificeAndBuybackSurviveAFork(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var land = game.Place(game.Alice, "Forest");
        var fog = game.Place(game.Alice, "Constant Mists", ZoneType.Hand);
        game.AddMana(game.Alice, "1G");
        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, fog))));

        var fork = SandboxGame.From(game.Players, new GameRandom(70227), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
        Assert.Contains(fork.Game.Players[0].Zones.Hand.GetCards(), card => card.Name == fog.Name);
        Assert.Contains(fork.Game.Players[0].Zones.Graveyard.GetCards(), card => card.Name == land.Name);

        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, fog.Zone);
        Assert.Equal(ZoneType.Graveyard, land.Zone);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task AnEscalateTapCannotUseTheCreatureThatMakesItsMana(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest", "Forest"]));
        var elf = Assert.IsAssignableFrom<Cards.Permanent>(game.Place(game.Alice, "Llanowar Elves"));
        elf.ClearSummoningSickness();
        var definition = CardDefinition.Instant("Escalate Payment Fixture", "{G}")
            .WithAbility(new OptionalCastPriceDef(OptionalPriceKind.Escalate, Seq.Of<CostDef>(new CostDef.TapPermanents(1, "creature"))))
            .Spell(static _ => { }, new EffectDef.Modal(1, 2, Seq.Of(
                EffectDef.Modal.CreateMode(default, new EffectDef.Draw(new QuantityDef.Fixed(1))),
                EffectDef.Modal.CreateMode(default, new EffectDef.Draw(new QuantityDef.Fixed(2)))))).Build();
        var spell = (Cards.Card)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        var context = game.Context();
        var dry = new OfferDryRun(context, game.Services.Effects);
        Assert.Single(CastOptions.Candidates(game.Alice, context)
            .Where(option => ReferenceEquals(option.Card, spell)).Select(dry.Offer).OfType<CastOption>());

        var forest = game.Place(game.Alice, "Forest");
        game.Script(game.Alice).QueueManaFrom(forest);
        game.Script(game.Alice).QueueModes(0, 1);
        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, spell))));
        Assert.True(elf.IsTapped);
        await game.ResolveAsync();
        Assert.Equal(3, game.Alice.Zones.Hand.GetCards().Count());
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task BuybackUsesTheWholePriceAndReturnsToTheOwner(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var owner = game.Players[^1];
        var capsize = (Cards.Card)game.Place(owner, "Capsize", ZoneType.Graveyard);
        capsize.GrantRuntimeGraveyardNonOwnerCast(game.Alice, anyTypeMana: false);
        game.Place(game.Alice, "Goblin Electromancer");
        var target = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        game.Place(game.Bob, "Sphere of Resistance");
        game.AddMana(game.Alice, "5UU");
        game.Script(game.Alice).QueueTargets([target]);

        var way = PaidWay(game, capsize);
        Assert.Equal("{5}{U}{U}", way.ManaCost.ToBraceString());
        Assert.True(await game.ActAsync(game.Alice, Action(way)));
        Assert.Equal(7, Assert.IsType<Spell>(game.Services.Stack.Top).ManaSpent.Total);
        await game.ResolveAsync();

        Assert.Contains(capsize, owner.Zones.Hand.GetCards());
        Assert.DoesNotContain(capsize, game.Alice.Zones.Hand.GetCards());
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task APriceThatBuysEveryModeAsksForNoModes(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var ring = game.Place(game.Bob, "Sol Ring");
        var forest = game.Place(game.Bob, "Forest");
        var rust = game.Place(game.Alice, "Rain of Rust", ZoneType.Hand);
        game.AddMana(game.Alice, "6RRR");
        game.Script(game.Alice).QueueTargets([ring]);
        game.Script(game.Alice).QueueTargets([forest]);

        // No mode is queued: the script would fail if it were asked (CR 702.42a).
        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, rust))));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, ring.Zone);
        Assert.Equal(ZoneType.Graveyard, forest.Zone);
    }

    [Fact]
    public async Task ARestoredSpellKeepsTheLifeItsBuybackTook()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears");
        var slaughter = game.Place(game.Alice, "Slaughter", ZoneType.Hand);
        game.AddMana(game.Alice, "2BB");
        game.Script(game.Alice).QueueTargets([target]);
        Assert.True(await game.ActAsync(game.Alice, Action(PaidWay(game, slaughter))));

        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        var definition = game.Context().SpellDefinitions!.Invoke(slaughter, game.Alice)!;
        var restored = spell.Program!.Additional.Select(paid => paid.Bind(definition, spell)).ToArray();
        Assert.Equal(4, Assert.Single(restored.OfType<PayLifeAdditionalCost>()).Amount);
    }

    [Theory]
    [InlineData("Fanning the Flames", "Mountain", 5, false)]
    [InlineData("Fanning the Flames", "Mountain", 8, true)]
    [InlineData("Reaping the Rewards", "Plains", 5, false)]
    [InlineData("Reaping the Rewards", "Plains", 8, true)]
    public async Task BothBotsBuyBackOnlyWithResourcesToSpare(string name, string land, int lands, bool bought)
    {
        foreach (var client in new[] { false, true })
        {
            var deck = Enumerable.Repeat(land, 20).ToArray();
            using var game = new TestGame(new(Life: 6, Deck: deck), new(Deck: deck));
            for (var i = 0; i < lands; i++) game.Place(game.Alice, land);
            game.Place(game.Bob, "Hill Giant");
            game.Place(game.Alice, name, ZoneType.Hand);
            foreach (var player in game.Players)
                game.SetAgent(player, client
                    ? new Majik.Bot.BotPlayerAgent(player, new Majik.Bot.BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
                    : new HeuristicBotAgent());
            var casts = game.Record<Majik.Core.Domain.DomainEvents.SpellCastEvent>();
            await game.PlayOnAsync(game.Alice, 9, 9);

            var first = Assert.IsType<Spell>(casts.First(cast => cast.Spell.Card.Name == name).Spell);
            Assert.True(bought == first.ReturnToHandOnResolution, $"client bot: {client}");
            Assert.NotEqual(0, first.ChosenX);
        }
    }
}
