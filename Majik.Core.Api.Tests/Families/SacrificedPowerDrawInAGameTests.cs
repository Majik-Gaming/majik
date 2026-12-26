using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(SacrificedPowerDrawFamily.FamilyName)]
public sealed class SacrificedPowerDrawInAGameTests
{
    private const string GreaterGood = "Greater Good";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == GreaterGood;

    [Fact]
    public async Task GreaterGoodCostsTwoGenericAndTwoGreenAndResolvesAsAnEnchantment()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, GreaterGood, ZoneType.Hand);
        card.ManaCost.Should().Be("{2}{G}{G}");
        game.AddMana(game.Alice, "GCCC");
        (await game.CastAsync(game.Alice, card)).Should().BeFalse();
        card.Zone.Should().Be(ZoneType.Hand);

        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.HasType(CardType.Creature).Should().BeFalse();
        game.Alice.ManaPool.Units.Should().ContainSingle();
    }

    [Theory]
    [InlineData(0, 0, 6, 0)]
    [InlineData(0, 3, 6, -1)]
    [InlineData(3, 0, 6, 2)]
    [InlineData(3, 0, 4, int.MinValue)]
    public void BotValuesTheSacrificedCreaturesEffectivePowerAndMandatoryDiscard(
        int boost, int hand, int library, int cardGain)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        var enchantment = game.Place(payer, GreaterGood);
        var body = (Permanent)game.Place(payer, "Grizzly Bears");
        for (var i = 0; i < hand; i++) game.Place(payer, "Mountain", ZoneType.Hand);
        for (var i = 0; i < library; i++) game.Place(payer, "Forest", ZoneType.Library);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(body, boost, 0));

        var ability = Assert.Single(enchantment.Abilities.OfType<ActivatedAbility>());
        var expected = cardGain == int.MinValue
            ? int.MinValue
            : CreatureSacrificeActivationPolicy.PointsPerCard * cardGain - SacrificeTradePolicy.GiveUpValue(body);
        CreatureSacrificeActivationPolicy.Net(ability, payer, game.Players).Should().Be(expected);
    }

    [Fact]
    [Validates(GreaterGood, 1)]
    public async Task DrawUsesTheBoostedPowerAtSacrificeAndTheDiscardCanChooseNewCards()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var payer = game.Alice;
        var enchantment = (Permanent)game.Place(payer, GreaterGood);
        var body = (Permanent)game.Place(payer, "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(body, 3, 0));
        var library = payer.Zones.Library.GetCards().ToArray();
        var log = new List<(string Kind, ICard Card)>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(evt => log.Add(("draw", evt.Card)));
        game.Services.EventBus.Subscribe<DiscardedEvent>(evt => log.Add(("discard", evt.Card)));
        var ability = Assert.Single(enchantment.Abilities.OfType<ActivatedAbility>());

        (await game.ActivateAsync(payer, ability)).Should().BeTrue();
        body.Zone.Should().Be(ZoneType.Graveyard);
        enchantment.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Stack.Top.Should().BeOfType<StackActivation>();
        log.Should().BeEmpty();
        foreach (var card in library.Take(3)) game.Script(payer).QueueFromHand(card);
        await game.ResolveAsync();

        log.Where(entry => entry.Kind == "draw").Select(entry => entry.Card).Should().Equal(library.Take(5));
        log.Where(entry => entry.Kind == "discard").Select(entry => entry.Card).Should().Equal(library.Take(3));
        log.Select(entry => entry.Kind).Should().Equal(Enumerable.Repeat("draw", 5).Concat(Enumerable.Repeat("discard", 3)));
        payer.Zones.Hand.GetCards().Should().Equal(library.Skip(3).Take(2));
    }

    [Theory]
    [InlineData("Ornithopter", 0)]
    [InlineData("Char-Rumbler", -1)]
    public async Task WithoutAPositiveDrawTheAbilityStillDiscardsTheRemainingHand(string creature, int power)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var payer = game.Alice;
        var enchantment = game.Place(payer, GreaterGood);
        var body = (Permanent)game.Place(payer, creature);
        var hand = new[] { game.Place(payer, "Mountain", ZoneType.Hand), game.Place(payer, "Island", ZoneType.Hand) };
        var library = payer.Zones.Library.GetCards().ToArray();
        var discarded = new List<ICard>();
        game.Services.EventBus.Subscribe<DiscardedEvent>(evt => discarded.Add(evt.Card));

        body.GetEffectivePower().Should().Be(power);
        (await game.ActivateAsync(payer, Assert.Single(enchantment.Abilities.OfType<ActivatedAbility>()))).Should().BeTrue();
        await game.ResolveAsync();

        body.Zone.Should().Be(ZoneType.Graveyard);
        discarded.Should().BeEquivalentTo(hand);
        payer.Zones.Hand.GetCards().Should().BeEmpty();
        payer.Zones.Library.GetCards().Should().Equal(library);
    }

    [Fact]
    public async Task OnlyTheCurrentControllerCanPayWithTheirOwnCreatureDuringPriority()
    {
        using var game = new TestGame(bob: new(Deck: ScenarioKit.Library), carol: new());
        var enchantment = (Permanent)game.Place(game.Alice, GreaterGood);
        var land = game.Place(game.Alice, "Forest");
        var body = game.Place(game.Bob, "Craw Wurm");
        var ability = Assert.Single(enchantment.Abilities.OfType<ActivatedAbility>());
        game.SetTurn(game.Carol, StepStateType.Upkeep);

        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();
        (await game.ActivateAsync(game.Bob, ability)).Should().BeFalse();
        land.Zone.Should().Be(ZoneType.Battlefield);
        body.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.Register(ControlEffects.Gain(enchantment, game.Bob));

        (await game.ActivateAsync(game.Bob, ability)).Should().BeTrue();
        await game.ResolveAsync();

        body.Zone.Should().Be(ZoneType.Graveyard);
        land.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.Zones.Hand.Count.Should().Be(3);
        game.Alice.Zones.Hand.Count.Should().Be(0);
        game.Players.Should().OnlyContain(seat => seat.ManaPool.IsEmpty);
    }

    [Fact]
    public async Task StackedActivationsAndAStackCopyKeepTheirOwnSacrificedPower()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, carol: seat);
        var payer = game.Alice;
        var enchantment = game.Place(payer, GreaterGood);
        var body = (Permanent)game.Place(payer, "Grizzly Bears");
        var village = (Permanent)game.Place(payer, "Treetop Village");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(body, 3, 0));
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        game.AddMana(payer, "GG");
        (await game.ActivateAsync(payer, Assert.Single(village.Abilities.OfType<ActivatedAbility>()))).Should().BeTrue();
        await game.ResolveAsync();
        CurrentCharacteristics.HasType(village, CardType.Creature).Should().BeTrue();
        village.GetEffectivePower().Should().Be(3);

        game.Script(payer).QueueChoice(legal => [legal.Single(candidate => ReferenceEquals(candidate, body))]);
        var ability = Assert.Single(enchantment.Abilities.OfType<ActivatedAbility>());
        (await game.ActivateAsync(payer, ability)).Should().BeTrue();
        var original = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        (await game.ActivateAsync(payer, ability)).Should().BeTrue();
        var landPayment = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        var copy = Assert.IsType<StackActivation>(OntoTheStack.CopyActivation(game.Services.Stack, original, game.Bob, game.Services.EventBus));
        PaidPower(original).Should().Be(5);
        PaidPower(landPayment).Should().Be(3);
        PaidPower(copy).Should().Be(5);
        body.Zone.Should().Be(ZoneType.Graveyard);
        village.Zone.Should().Be(ZoneType.Graveyard);
        ScenarioKit.Leave(game, enchantment);

        game.Services.Stack.GetAll().OfType<StackActivation>().Should().HaveCount(3);
        var liveDraws = new List<(Guid Player, Guid Card)>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(evt => liveDraws.Add((evt.Player.Id, evt.Card.InstanceId)));
        await game.ResolveAsync();

        liveDraws.Select(evt => evt.Player).Should().Equal(Enumerable.Repeat(game.Bob.Id, 5).Concat(Enumerable.Repeat(payer.Id, 8)));
        payer.Zones.Hand.Count.Should().Be(2);
        game.Bob.Zones.Hand.Count.Should().Be(2);
        game.Carol.Zones.Hand.Count.Should().Be(0);
    }

    [Fact]
    public async Task APlayFromAForkUsesItsOwnSacrificeAndEffectivePower()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var source = game.Place(game.Alice, GreaterGood);
        var body = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var fork = SandboxGame.From(game.Players, new GameRandom(3199), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        fork.State.IsComplete.Should().BeTrue();
        var payer = fork.State.PlayerFor(game.Alice);
        var forkBody = (Permanent)fork.State.CardMap[body.InstanceId];
        var ability = Assert.Single(fork.State.CardMap[source.InstanceId].Abilities.OfType<ActivatedAbility>());

        using (fork.Driver.Open())
        {
            fork.Game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(forkBody, 3, 0));
            (await fork.Driver.ActAsync(payer, new PriorityAction.ActivateAbility(ability, []))).Should().BeTrue();
            PaidPower(Assert.IsType<StackActivation>(fork.Game.Services.Stack.Top)).Should().Be(5);
            await fork.Driver.PriorityRoundAsync();
        }

        forkBody.Zone.Should().Be(ZoneType.Graveyard);
        payer.Zones.Hand.Count.Should().Be(2);
        body.Zone.Should().Be(ZoneType.Battlefield);
        body.GetEffectivePower().Should().Be(2);
        game.Alice.Zones.Hand.Count.Should().Be(0);
    }

    [Fact]
    public async Task ReplayRebuildsThePendingReceiptAndTheResultingDrawAndDiscard()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(3199));
        var table = ReplayPosition();
        using var facade = table.Facade;
        var source = facade.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == GreaterGood);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var saves = new List<(GameSnapshot Save, string Fingerprint)>();
        var draws = 0;
        var discards = 0;
        facade.EventBus.Subscribe<CardDrawnEvent>(_ => { if (facade.LiveStack.CurrentlyResolving is StackActivation) draws++; });
        facade.EventBus.Subscribe<DiscardedEvent>(_ => { if (facade.LiveStack.CurrentlyResolving is StackActivation) discards++; });
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && ((saves.Count == 0 && facade.LiveStack.Count == 1) || (saves.Count == 1 && discards == 3)))
                saves.Add((facade.SaveSnapshot(), StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount)));
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, ability.Id)), maxTurns: 1);

        table.Problems.Should().BeEmpty();
        draws.Should().Be(6);
        discards.Should().Be(3);
        saves.Should().HaveCount(2);
        for (var index = 0; index < saves.Count; index++)
        {
            var (save, fingerprint) = saves[index];
            var restored = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(3199));
            using var replay = await GameFacade.FromSnapshot(restored, () => ReplayPosition().Facade).WaitAsync(HangGuard.Bound);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount).Should().Be(fingerprint);
            if (index == 0) PaidPower(Assert.IsType<StackActivation>(replay.LiveStack.Top)).Should().Be(6);
            else replay.LiveStack.Count.Should().Be(0);
        }
    }

    private static int PaidPower(StackActivation activation) => activation.PaidObjects.Single().Objects.Single().View.Power;

    private static LiveTable ReplayPosition()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [GreaterGood, "Craw Wurm"]), new Seat(), new Seat());
        table.KeepOpeningHands = true;
        return table;
    }
}
