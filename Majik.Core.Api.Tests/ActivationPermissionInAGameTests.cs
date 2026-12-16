using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class ActivationPermissionInAGameTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task OnlyTheControllerCanActivateAndTheOfferAgrees(int seats)
    {
        using var game = new TestGame(carol: new(), dave: seats == 4 ? new() : null);
        var source = game.Place(game.Alice, "Rootwalla");
        var ability = source.Abilities.OfType<IActivatedAbility>().Single();
        var forest = game.Place(game.Alice, "Forest");
        var walker = game.Place(game.Alice, new Planeswalker("Test Walker", "{2}", 3));
        var loyalty = new LoyaltyAbility(walker, +1, () => { });
        walker.AddAbility(loyalty);

        foreach (var player in game.Players)
        {
            game.SetTurn(player);
            game.AddMana(player, "1G");
            var offer = PriorityLegalActions.Build(game.Context(player));
            var allowed = player == game.Alice;
            Assert.Equal(allowed, offer.ActivatableAbilities.Any(a => a.AbilityId == ability.Id));
            Assert.Equal(allowed, offer.ActivatableAbilities.Any(a => a.AbilityId == loyalty.Id));
            Assert.Equal(allowed, offer.ActivatableAbilities.Any(a => a.PermanentInstanceId == forest.InstanceId));
            Assert.DoesNotContain(offer.UnavailableAbilities ?? [], a => a.PermanentInstanceId == source.InstanceId);
            if (!allowed)
            {
                var prompts = new List<BotDecisionRecord>();
                game.SetAgent(player, new RecordingPlayerAgent(game.Script(player), record =>
                {
                    prompts.Add(record);
                    return Task.CompletedTask;
                }));
                await Refused(game, player, ability);
                Assert.False(await game.ActAsync(player, new PriorityAction.ActivateLoyaltyAbility(loyalty, [])));
                Assert.Empty(prompts);
                Assert.Equal(3, walker.Loyalty);
            }
        }

        game.SetTurn(game.Alice);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateLoyaltyAbility(loyalty, [])));
        Assert.Equal(4, walker.Loyalty);
    }

    [Fact]
    public async Task ControlChangesMidTurnAndTheStackKeepsItsActivator()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Player? resolvedFor = null;
        var ability = new ActivatedAbility(source, game.Alice, costs: [new ManaCostCost("1G")],
            effects: [Fx.Inline("Record the resolving player", rc => { resolvedFor = rc.YouOf(game.Alice); return ValueTask.CompletedTask; })]);
        source.AddAbility(ability);
        game.AddMana(game.Alice, "1G");
        game.AddMana(game.Carol, "1G");
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));

        await Refused(game, game.Alice, ability);
        Assert.True(await game.ActivateAsync(game.Carol, ability));
        var onStack = Assert.IsAssignableFrom<IActivatedAbility>(game.Services.Stack.Top);
        Assert.Same(game.Carol, onStack.Controller);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.Leave(source, ZoneType.Exile);
        Assert.Same(game.Carol, onStack.Controller);
        await game.ResolveAsync();
        Assert.Same(game.Carol, resolvedFor);
        Assert.Equal(0, game.Services.Stack.Count);
    }

    [Fact]
    public async Task ControlReturnsAtCleanup()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        var source = (Permanent)game.Place(game.Alice, "Rootwalla");
        var ability = source.Abilities.OfType<IActivatedAbility>().Single();
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(source, game.Bob));
        Assert.Same(game.Bob, source.Controller);
        await game.RunTurnAsync(game.Alice, turn: 1);
        Assert.Same(game.Alice, source.Controller);
        game.SetTurn(game.Bob, turn: 2);
        game.AddMana(game.Alice, "1G");
        game.AddMana(game.Bob, "1G");

        await Refused(game, game.Bob, ability);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
    }

    /// <summary>The source may be given up for the mana that pays for its own ability, unless
    /// another part of the cost still needs it on the battlefield (Rules 118.3, 400.7, 602.2b).</summary>
    [Theory]
    [InlineData("mana only", true)]
    [InlineData("tap source", false)]
    [InlineData("put counter", false)]
    [InlineData("remove counter", false)]
    public async Task ASourceSacrificedForItsOwnManaCantPayAnotherCost(string costs, bool allowed)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        source.ClearSummoningSickness();
        ICost[] sourceCosts = costs switch
        {
            "tap source" => [AdditionalCost.Tap(source)],
            "put counter" => [new AddCounterCost(source, CounterType.PlusOnePlusOne)],
            "remove counter" => [new RemovePlusOnePlusOneCounterCost(source, 1)],
            _ => [],
        };
        if (costs == "remove counter") Majik.Core.Services.CountersService.Add(source, CounterType.PlusOnePlusOne, 1);
        var ability = new ActivatedAbility(source, game.Alice, costs: [new ManaCostCost("G"), .. sourceCosts]);
        source.AddAbility(ability);
        game.Script(game.Alice).QueueManaFrom(game.Place(game.Alice, "Phyrexian Altar"));

        Assert.Equal(allowed, await game.ActivateAsync(game.Alice, ability));
        if (allowed) Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(allowed ? 1 : 0, game.Services.Stack.Count);
        Assert.False(source.IsTapped);
        if (source.Zone != ZoneType.Battlefield) Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task ControlCanEndWhileMakingManaWithoutUndoingTheActivation()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Bob, "Rootwalla");
        var keeper = game.Place(game.Alice, "Grizzly Bears");
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(source, game.Alice, keeper));
        game.AddMana(game.Alice, "1");
        game.Script(game.Alice).QueueManaFrom(altar);
        game.Script(game.Alice).QueueChoice(candidates =>
        {
            Assert.Contains(keeper, candidates);
            return [keeper];
        });

        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<IActivatedAbility>().Single()));
        Assert.Equal(ZoneType.Graveyard, keeper.Zone);
        Assert.Same(game.Bob, source.Controller);
        Assert.Same(game.Alice, Assert.IsAssignableFrom<IActivatedAbility>(game.Services.Stack.Top).Controller);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("borrowed Forest")]
    [InlineData("tap source")]
    [InlineData("put counter")]
    public async Task AnOwnersDepartureDuringPaymentOnlyReversesAnUnpayableActivation(string? lostCost)
    {
        var borrowForest = lostCost == "borrowed Forest";
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Bob, "Rootwalla");
        var ability = source.Abilities.OfType<IActivatedAbility>().Single();
        var sourceCost = lostCost switch
        {
            "tap source" => (ICost)AdditionalCost.Tap(source),
            "put counter" => new AddCounterCost(source, CounterType.PlusOnePlusOne),
            _ => null,
        };
        if (sourceCost is not null)
        {
            source.RemoveAbility(ability);
            ability = new ActivatedAbility(source, game.Bob, costs: [new ManaCostCost("1G"), sourceCost]);
            source.AddAbility(ability);
        }
        var forest = (Permanent)game.Place(borrowForest ? game.Bob : game.Alice, "Forest");
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        source.ClearSummoningSickness();
        if (borrowForest) game.Services.Effects.Register(ControlEffects.Gain(forest, game.Alice));
        game.AddMana(game.Alice, "1");
        var reversals = game.Record<ActivationReversedEvent>();
        game.Script(game.Alice).QueueMana(request =>
        {
            _ = game.Game.ConcedeWhenNextChecked(game.Bob);
            return request.AnswerFrom([forest]);
        });

        var allowed = lostCost is null;
        Assert.Equal(allowed, await game.ActivateAsync(game.Alice, ability));
        Assert.True(game.Bob.HasLost);
        Assert.NotEqual(ZoneType.Battlefield, source.Zone);
        Assert.Equal(allowed ? 1 : 0, game.Services.Stack.Count);
        Assert.Equal(allowed, forest.IsTapped);
        Assert.False(source.IsTapped);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
        if (!allowed) Assert.Contains("cannot be paid", Assert.Single(reversals).Reason);
        else Assert.Empty(reversals);
    }

    [Fact]
    public async Task AnOwnersDepartureWhileXIsAnnouncedReversesTheActivationAtOnce()
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Bob, new Artifact("Test Rod", ""));
        var ability = new ActivatedAbility(source, game.Bob, costs: [new ManaCostCost("X")]);
        source.AddAbility(ability);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var answers = new List<BotDecisionRecord>();
        game.Script(game.Alice).QueueX(1);
        game.Script(game.Alice).QueueX(1);
        game.SetAgent(game.Alice, new RecordingPlayerAgent(game.Script(game.Alice), record =>
        {
            answers.Add(record);
            _ = game.Game.ConcedeWhenNextChecked(game.Bob);
            return Task.CompletedTask;
        }));
        var reversals = game.Record<ActivationReversedEvent>();

        Assert.False(await game.ActivateAsync(game.Alice, ability));
        Assert.True(source.HasLeftTheGame);
        Assert.Single(answers);
        Assert.Equal("601.2b", Assert.Single(reversals).Rule);
        Assert.False(forest.IsTapped);
        Assert.Equal(0, game.Services.Stack.Count);
    }

    // CR 118.3, 606.4 — a loyalty cost is counters on the planeswalker, which is no longer in the game.
    [Theory]
    [InlineData(+1)]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ALoyaltyCostCannotBePaidOnceThePlaneswalkerHasLeftTheGame(int change)
    {
        using var game = new TestGame(carol: new());
        var walker = game.Place(game.Bob, new Planeswalker("Test Walker", "{2}", 3));
        var ability = new LoyaltyAbility(walker, change, () => { });
        walker.AddAbility(ability);
        game.Services.Effects.Register(ControlEffects.Gain(walker, game.Alice));
        var cost = new LoyaltyCost(ability);
        Assert.True(cost.CanPay(game.Alice));

        var leaving = game.Game.ConcedeWhenNextChecked(game.Bob);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        await leaving;

        Assert.True(walker.HasLeftTheGame);
        Assert.False(cost.CanPay(game.Alice));
        Assert.Throws<InvalidOperationException>(() => ability.PayLoyaltyCost());
    }

    [Fact]
    public async Task AnUncontrolledBattlefieldSourceDefaultsToItsOwner()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Rootwalla");
        var ability = source.Abilities.OfType<IActivatedAbility>().Single();
        source.ChangeController(null);
        Assert.Null(source.Controller);
        game.AddMana(game.Alice, "1G");
        game.AddMana(game.Bob, "1G");

        await Refused(game, game.Bob, ability);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
    }

    [Theory]
    [InlineData(ZoneType.Command)]
    [InlineData(ZoneType.Stack)]
    [InlineData(ZoneType.Sideboard)]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Library)]
    public async Task APrintedBattlefieldAbilityWorksOnlyOnTheBattlefield(ZoneType zone)
    {
        using var game = new TestGame();
        var source = zone == ZoneType.Stack ? game.Game.CreateCard(game.Alice, "Rootwalla")
            : game.Place(game.Alice, "Rootwalla", zone);
        if (zone == ZoneType.Stack) game.PushSpell(game.Alice, source);
        var ability = source.Abilities.OfType<IActivatedAbility>().Single();
        foreach (var player in game.Players)
        {
            game.AddMana(player, "1G");
            await Refused(game, player, ability);
        }
    }

    [Fact]
    public async Task AGrantedAbilityBelongsToTheBearerWhileTheGrantLasts()
    {
        using var game = new TestGame(carol: new());
        var bearer = game.Place(game.Bob, "Grizzly Bears");
        var aura = game.Place(game.Alice, "Splinter Twin", ZoneType.Hand);
        game.AddMana(game.Alice, "2RR");
        Assert.True(await game.CastAsync(game.Alice, aura, bearer));
        await game.ResolveAsync();
        var granted = bearer.Abilities.OfType<IActivatedAbility>().Single();
        await Refused(game, game.Alice, granted);
        Assert.True(await game.ActivateAsync(game.Bob, granted));
        await game.ResolveAsync();
        game.Leave(aura, ZoneType.Graveyard);
        ((Permanent)bearer).Untap();

        await Refused(game, game.Bob, granted);
    }

    [Fact]
    public async Task AnAbilityWorksAgainAfterAnAbilityRemovingEffectEnds()
    {
        using var game = new TestGame(bob: new(Deck: ["Island"]));
        var source = game.Place(game.Alice, "Rootwalla");
        var ability = source.Abilities.OfType<IActivatedAbility>().Single();
        var dressDown = game.Enter(game.Bob, "Dress Down");
        await game.ResolveAsync();
        game.AddMana(game.Alice, "1G");

        await Refused(game, game.Alice, ability);
        game.Leave(dressDown, ZoneType.Graveyard);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
    }

    [Theory]
    [InlineData("Street Wraith", ZoneType.Hand)]
    [InlineData("Hellspark Elemental", ZoneType.Graveyard)]
    public async Task OnlyTheOwnerCanActivateAnAbilityInHandOrGraveyard(string name, ZoneType zone)
    {
        using var game = new TestGame(bob: new(Deck: ["Mountain"]));
        var source = game.Place(game.Bob, name);
        source.ChangeController(game.Alice);
        game.Leave(source, zone);
        var ability = source.Abilities.OfType<IActivatedAbility>().Single(a => ActivationZone.WorksFrom(a, zone));
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "1R");
        game.AddMana(game.Bob, "1R");

        await Refused(game, game.Alice, ability);
        Assert.True(await game.ActivateAsync(game.Bob, ability));
    }

    [Fact]
    public async Task TheAbilityOfTheFaceThatIsDownIsRefused()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Delver of Secrets // Insectile Aberration");
        var front = new ActivatedAbility(source, game.Alice);
        source.AddFrontFaceAbility(front);
        source.MdfcState!.Transform();
        Assert.DoesNotContain(front, source.Abilities);

        await Refused(game, game.Alice, front);
    }

    [Fact]
    public async Task TheFacadeRefusesAnActivationThatItDidNotOffer()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Rootwalla", "Forest", "Forest"]),
            new Seat(Battlefield: ["Rootwalla"]));
        using var facade = table.Facade;
        await facade.StartAsync();
        var other = table.In(table.Bob, ZoneType.Battlefield, "Rootwalla");
        var ability = other.Abilities.OfType<IActivatedAbility>().Single();
        var command = new ActivateAbilityCommand(other.InstanceId, ability.Id) { PlayerId = table.Alice.Id };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => facade.SubmitAsync(command));
        Assert.Contains("not offered", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, facade.LiveStack.Count);
    }

    [Fact]
    public async Task ARecordedActivationReplaysIntoTheSameGame()
    {
        const int seed = 6186;
        var records = new List<BotDecisionRecord>();
        string fingerprint;
        using (DeterministicIdScope.Push(new DeterministicIdSource(seed)))
        using (var live = new TestGame(seed: seed))
        {
            var ability = Arrange(live);
            var bot = live.Script(live.Alice);
            bot.QueuePriority(new PriorityAction.ActivateAbility(ability, []));
            live.SetAgent(live.Alice, new RecordingPlayerAgent(bot, record =>
            {
                records.Add(record);
                return Task.CompletedTask;
            }));
            await live.PlayOnAsync(live.Alice, turn: 1, lastTurn: 1);
            Assert.True(ability.IsUsedUpOnTurn(1));
            Assert.Contains(records, r => r.Payload is ActivateAbilityPayload);
            fingerprint = Fingerprint(live);
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = new TestGame(seed: seed);
        var replayedAbility = Arrange(replay);
        var reader = new ScriptedPlayerAgent(JsonSerializer.Deserialize<BotDecisionRecord[]>(JsonSerializer.Serialize(records))!);
        replay.SetAgent(replay.Alice, reader);
        await replay.PlayOnAsync(replay.Alice, turn: 1, lastTurn: 1);
        Assert.True(replayedAbility.IsUsedUpOnTurn(1));
        Assert.Equal(records.Count, reader.Consumed);
        Assert.Equal(fingerprint, Fingerprint(replay));

        static ActivatedAbility Arrange(TestGame game)
        {
            game.Place(game.Alice, "Forest");
            game.Place(game.Alice, "Forest");
            return game.Place(game.Alice, "Rootwalla").Abilities.OfType<ActivatedAbility>().Single();
        }

        static string Fingerprint(TestGame game) => StateFingerprint.Of(game.Players, game.Services.Stack,
            game.Services.Triggers.PendingCount, includeStackIdentity: true);
    }

    [Fact]
    public async Task EachControllerCanActivateOnlyTheirCopy()
    {
        using var game = new TestGame();
        var original = game.Place(game.Alice, "Rootwalla");
        var copy = game.Place(game.Bob, "Clone", ZoneType.Hand);
        game.AddMana(game.Bob, "3U");
        game.Script(game.Bob).QueueFromPile(original);
        game.SetTurn(game.Bob);
        Assert.True(await game.CastAsync(game.Bob, copy));
        await game.ResolveAsync();
        var originalAbility = original.Abilities.OfType<IActivatedAbility>().Single();
        var copiedAbility = copy.Abilities.OfType<IActivatedAbility>().Single();
        Assert.NotSame(originalAbility, copiedAbility);
        game.AddMana(game.Alice, "1G");
        game.AddMana(game.Bob, "1G");

        await Refused(game, game.Bob, originalAbility);
        await Refused(game, game.Alice, copiedAbility);
        Assert.True(await game.ActivateAsync(game.Bob, copiedAbility));
        await game.ResolveAsync();
        Assert.True(await game.ActivateAsync(game.Alice, originalAbility));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoyaltyRequiresTheCurrentAbilityAndController(bool loseAbility)
    {
        using var game = new TestGame(carol: new());
        var walker = game.Place(game.Alice, new Planeswalker("Test Walker", "{2}", 3));
        var ability = new LoyaltyAbility(walker, +1, () => { });
        walker.AddAbility(ability);
        var action = new PriorityAction.ActivateLoyaltyAbility(ability, []);
        game.SetTurn(game.Bob);
        Assert.False(await game.ActAsync(game.Bob, action));
        walker.ChangeController(null);
        game.SetTurn(game.Alice);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();

        game.Services.Effects.Register(ControlEffects.Gain(walker, game.Carol));
        game.SetTurn(game.Carol, turn: 2);
        walker.LoyaltyAbilityActivatedThisTurn = false;
        if (loseAbility) walker.RemoveAbility(ability);
        Assert.Equal(!loseAbility, await game.ActAsync(game.Carol, action));
        Assert.Equal(loseAbility ? 4 : 5, walker.Loyalty);
    }

    private static async Task Refused(TestGame game, Player player, IActivatedAbility ability)
    {
        var source = Assert.IsAssignableFrom<Card>(ability.Source);
        var before = (player.ManaPool.Total, player.LifeTotal, player.Zones.Hand.Count,
            (source as Permanent)?.IsTapped, game.Services.Stack.Count);
        Assert.False(await game.ActivateAsync(player, ability));
        Assert.Equal(before, (player.ManaPool.Total, player.LifeTotal, player.Zones.Hand.Count,
            (source as Permanent)?.IsTapped, game.Services.Stack.Count));
    }
}
