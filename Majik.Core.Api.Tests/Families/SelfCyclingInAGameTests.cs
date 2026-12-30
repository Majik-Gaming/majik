using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Keywords;
using Majik.Core.Primitives;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.CardText;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SelfCyclingInAGameTests
{
    internal const string Sweep = "destroy all artifacts and enchantments";
    internal const string Head = "When you cycle this card";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Fractured Sanity", 1)]
    [Validates("Fractured Sanity", 2)]
    [Validates("Fractured Sanity", 3)]
    public async Task FracturedSanityMillsEachOpponentWhenCastOrCycled(int seats)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Wastes", 16).ToArray());
        foreach (var cycle in new[] { false, true })
        {
            using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
            if (cycle) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
            var card = game.Place(game.Alice, "Fractured Sanity", ZoneType.Hand);
            var actions = game.Record<KeywordActionEvent>();
            var amount = cycle ? 4 : 14;
            var top = game.Players.Skip(1).ToDictionary(player => player,
                player => player.Zones.Library.GetCards().Take(amount).ToArray());
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, cycle ? "1U" : "UUU");
            Assert.True(cycle ? await game.ActivateAsync(game.Alice, Cycling(card)) : await game.CastAsync(game.Alice, card),
                $"Fractured Sanity can {(cycle ? "cycle" : "be cast")}. {CardImplementation.RefusalOf(card)?.Reason}");
            Assert.Equal(0, game.Alice.ManaPool.Total);
            await game.ResolveAsync();

            // CR 702.29a and 614.6: replacing the discard moves the card to exile and the cycling trigger still fires.
            var milled = actions.Where(evt => evt.Action == KeywordActionFamilies.Mill).ToArray();
            Assert.Equal(game.Players.Skip(1), milled.Select(evt => evt.Player));
            Assert.All(milled, evt =>
            {
                Assert.Equal(amount, evt.Amount);
                Assert.All(top[evt.Player], obj => Assert.Equal(cycle ? ZoneType.Exile : ZoneType.Graveyard, obj.Zone));
                // CR 701.17c: cards exiled face up instead are still the milled cards.
                Assert.Equal(top[evt.Player], evt.Objects);
            });
            Assert.Equal(cycle ? ZoneType.Exile : ZoneType.Graveyard, card.Zone);
            Assert.Equal(cycle ? 1 : 0, game.Alice.Zones.Hand.GetCards().Count());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CounteringEitherEntryLeavesTheOther(bool counterSweep)
    {
        using var game = CyclingGame();
        var wave = game.Place(game.Alice, "Dismantling Wave", ZoneType.Hand);
        var counter = game.Place(game.Bob, "Tale's End", ZoneType.Hand);
        var artifact = DestroyTargetInstructionGame.Trinket(game, game.Bob);
        var draws = game.Record<CardDrawnEvent>();
        game.AddMana(game.Alice, "6WW");
        game.AddMana(game.Bob, "1U");

        Assert.True(await game.ActivateAsync(game.Alice, Cycling(wave)));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        var entries = game.Services.Stack.TargetableEntries().ToArray();
        Assert.Equal(2, entries.Length);
        Assert.IsType<StackActivation>(game.Services.Stack.GetAll()[0]);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.GetAll()[1]);
        Assert.True(await game.CastAsync(game.Bob, counter, entries[counterSweep ? 1 : 0]));
        await game.ResolveAsync();

        Assert.Equal(counterSweep ? ZoneType.Battlefield : ZoneType.Graveyard, artifact.Zone);
        Assert.Equal(counterSweep ? 1 : 0, draws.Count);
    }

    [Fact]
    public void TheTriggerReadsBackAsPrinted()
    {
        var line = Head + ", " + Sweep + ".";
        var wave = EmbeddedCardRepository.Shared.GetByName("Dismantling Wave")!;
        Assert.NotNull(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, wave, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SecondEffectCase]
    public async Task TheSweepUsesTheSameBatchAfterExileOrAGraveyardDeparture(bool replaceDiscard)
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = CyclingGame();
        var you = game.Alice;
        var wave = game.Place(you, "Dismantling Wave", ZoneType.Hand);
        if (replaceDiscard)
            await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var victims = DestroyKindsInstructionGame.PutVictims(game, you, Sweep)
            .Concat(Enumerable.Range(0, 96).Select(_ => DestroyTargetInstructionGame.Trinket(game, game.Bob)))
            .Append((Permanent)game.Place(game.Bob, "Ornithopter")).ToArray();
        var indestructible = DestroyKindsInstructionGame.Fixture(game, game.Carol, CardType.Enchantment, CardType.Artifact);
        using (game.Game.EnterScope())
            EffectDef.GrantKeywords.GrantTo(indestructible, "Indestructible");
        var moved = game.Record<CardMovedEvent>();
        var draws = game.Record<CardDrawnEvent>();

        game.AddMana(you, "6WW");
        Assert.True(await game.ActivateAsync(you, Cycling(wave)));
        Assert.Equal(replaceDiscard ? ZoneType.Exile : ZoneType.Graveyard, wave.Zone);
        var afterDiscard = wave.Ref;
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Equal(afterDiscard, firing.SourceObject);
        Assert.Same(you, firing.Controller);
        if (!replaceDiscard)
            game.Services.Zones.MoveCard(wave, ZoneType.Graveyard, ZoneType.Exile, you);

        await ResolveNext(game, you);
        Assert.Empty(draws);
        Assert.Equal(ZoneType.Battlefield, indestructible.Zone);
        Assert.All(victims, victim => Assert.NotEqual(ZoneType.Battlefield, victim.Zone));
        var destroyed = moved.Where(move => victims.Contains(move.Card) && move.FromZone == ZoneType.Battlefield).ToArray();
        Assert.Equal(victims.Length, destroyed.Length);
        Assert.Equal(victims.Length, destroyed.Select(move => move.Card).Distinct().Count());
        Assert.NotNull(destroyed[0].Simultaneous);
        Assert.All(destroyed, move => Assert.Same(destroyed[0].Simultaneous, move.Simultaneous));

        await game.ResolveAsync();
        Assert.Single(draws);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheCyclingCostTriggersTheCard(bool typecycling)
    {
        using var game = CyclingGame();
        var you = game.Alice;
        var price = new CostDef.Mana("{1}");
        var definition = CardDefinition.Creature("Fixture cycling witness", "{2}", 2, 2)
            .WithAbility(typecycling ? new CyclingDef(price, new CyclingQuality.Type(CardType.Land)) : new CyclingDef(price))
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.SelfCycles(), new EffectDef.GainLife(QuantityDef.Of(3))))
            .Build();
        Card Place() => (Card)game.Place(you, DefinitionBuild.Build(definition, you), ZoneType.Hand);
        var ordinary = Place();
        var otherCost = Place();
        var cycling = Place();
        using (game.Game.EnterScope())
        {
            Fx.DiscardCard(you, ordinary, wasCost: false);
            new Majik.Core.Costs.DiscardSelfCost(otherCost).Pay(you);
        }
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        game.AddMana(you, "1");

        var cycles = game.Record<CardCycledEvent>();
        Assert.True(await game.ActivateAsync(you, Cycling(cycling)));
        var original = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        var fork = SandboxGame.From(game.Players, new GameRandom(29),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
            EmbeddedCardRepository.Shared);
        var copiedSeat = fork.State.PlayerFor(you);
        Assert.IsType<StackActivation>(fork.Game.Services.Stack.Top);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Single(copiedSeat.Zones.Hand.GetCards());
        Assert.Equal(you.LifeTotal + 3, copiedSeat.LifeTotal);
        Assert.Empty(you.Zones.Hand.GetCards());

        OntoTheStack.CopyActivation(game.Services.Stack, original, you, game.Services.EventBus);
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        Assert.Equal(3, game.Services.Stack.Count);
        Assert.Same(cycling, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
        var life = you.LifeTotal;

        await game.ResolveAsync();
        Assert.Single(cycles);
        Assert.Equal(life + 3, you.LifeTotal);
    }

    [Fact]
    public async Task ACopyOfTheSweepResolvesIndependentlyOfTheOriginal()
    {
        using var game = CyclingGame();
        var wave = game.Place(game.Alice, "Dismantling Wave", ZoneType.Hand);
        var first = DestroyTargetInstructionGame.Trinket(game, game.Bob);
        var cycles = game.Record<CardCycledEvent>();
        game.AddMana(game.Alice, "6WW");
        Assert.True(await game.ActivateAsync(game.Alice, Cycling(wave)));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        var original = Assert.IsType<StackEntry>(game.Services.Stack.TargetableEntries()[^1]);

        var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, game.Bob, game.Services.EventBus);
        Assert.Same(game.Bob, copy.Controller);
        Assert.Same(wave, copy.Source);
        await ResolveNext(game, game.Alice);
        Assert.Equal(ZoneType.Graveyard, first.Zone);

        var second = DestroyTargetInstructionGame.Trinket(game, game.Bob);
        await ResolveNext(game, game.Alice);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.IsType<StackActivation>(game.Services.Stack.Top);
        Assert.Single(cycles);
    }

    [Fact]
    public async Task SimultaneousDeathsSeeEachOtherAndGoOnTheStackInTurnOrder()
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = CyclingGame();
        game.SetTurn(game.Bob);
        var frame = new TriggeredAbilityDef(
            new TriggerDef.ObjectLeaves(TriggerPlayer.APlayer, ObjectFilter.Is(CardType.Creature), DepartureEvent.Dies, Another: true),
            new EffectDef.GainLife(QuantityDef.Of(1)));
        var watcher = CardDefinition.Creature("Sweep death watcher", "{2}", 2, 2).WithType(CardType.Artifact)
            .WithAbility(frame).Build();
        var first = game.Place(game.Bob, DefinitionBuild.Build(watcher, game.Bob));
        var last = game.Players[^1];
        var second = game.Place(last, DefinitionBuild.Build(watcher, last));
        var wave = game.Place(game.Alice, "Dismantling Wave", ZoneType.Hand);
        game.AddMana(game.Alice, "6WW");
        Assert.True(await game.ActivateAsync(game.Alice, Cycling(wave)));
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Bob);
        await ResolveNext(game, game.Bob);
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);

        await DefendingPlayerDamageInAGameTests.Announce(game, game.Bob);
        Assert.Equal(new[] { first, second },
            game.Services.Stack.GetAll().OfType<TriggeredAbility>().Select(firing => firing.Source));
        await game.ResolveAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheCyclingPlayerLeavingRemovesBothOfTheirAbilities(bool announceFirst)
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = CyclingGame();
        var wave = game.Place(game.Alice, "Dismantling Wave", ZoneType.Hand);
        var stays = DestroyTargetInstructionGame.Trinket(game, game.Bob);
        game.AddMana(game.Alice, "6WW");
        Assert.True(await game.ActivateAsync(game.Alice, Cycling(wave)));
        if (announceFirst) await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);

        var concession = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        Assert.True(game.Alice.HasLost);
        Assert.Equal(ZoneType.Battlefield, stays.Zone);
        Assert.Null(game.Services.Stack.Top);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    private static TestGame CyclingGame() => new(alice: new(Deck: ["Forest", "Forest", "Forest"]));

    [Theory]
    [InlineData("Whenever you cycle this card")]
    [InlineData("When you discard this card")]
    [InlineData("When you cycle a card")]
    [InlineData("When you cycle this card for the first time each turn")]
    public void AChangedHeadDoesNotReadAsTheCardsOwnCycling(string head) =>
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(head + ", " + Sweep + ".",
            EmbeddedCardRepository.Shared.GetByName("Dismantling Wave")!, out _));

    internal static async Task ResolveNext(TestGame game, Player you)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(you));
        game.CheckStateBasedActions();
    }

    internal static ActivatedAbility Cycling(Card card) =>
        Assert.Single(card.Abilities.OfType<ActivatedAbility>(), ability => ability.Costs.OfType<Majik.Core.Costs.DiscardSelfCost>().Any(cost => cost.Cycling));
}
