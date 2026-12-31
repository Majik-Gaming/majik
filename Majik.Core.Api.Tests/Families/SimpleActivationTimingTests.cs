using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>When the costs of a simple activation are paid and what may happen around it, with the printed cards
/// (CR 602.2b, 601.2g, 601.2h, 603.3, 302.6, 701.21a).</summary>
[Trait("Category", "Guard")]
[OwnCardRows("Checks activation timing, the state before resolution and replay of an ability already on the stack.")]
public sealed class SimpleActivationTimingTests
{
    private const string Market = "High Market";
    private const string Orb = "Zuran Orb";
    private const string Vault = "Phyrexian Vault";

    private static TestGame Game(int seats = 2)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        return new TestGame(Seat(), Seat(), seats >= 3 ? Seat() : null, dave: seats >= 4 ? Seat() : null);
    }

    private static Permanent Put(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    // The one ability of a card that is not a mana ability.
    private static ActivatedAbility Ability(Permanent source) => source.Abilities.OfType<ActivatedAbility>().First();

    private static async Task<bool> Activate(TestGame game, Player player, Permanent source, params Permanent[] sacrificed)
    {
        foreach (var one in sacrificed) game.Script(player).QueueChoice(_ => [one]);
        var activated = await game.ActivateAsync(player, Ability(source));
        game.Script(player).DiscardQueuedAnswers();
        return activated;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCreatureIsGoneBeforeAnOpponentHasPriority(int seats)
    {
        using var game = Game(seats);
        var market = Put(game, game.Alice, Market);
        var creature = Put(game, game.Alice, "Grizzly Bears");

        (await Activate(game, game.Alice, market)).Should().BeTrue();
        creature.Zone.Should().Be(ZoneType.Graveyard, "a cost can't be answered (CR 602.2b): nothing is left to target");
        game.Services.Stack.Count.Should().Be(1);
        await game.ResolveAsync();

        game.Players.Select(p => p.LifeTotal).Should().Equal(game.Players.Select(p => p == game.Alice ? 21 : 20));
    }

    /// <summary>CR 603.3: what triggers on the sacrificed creature is put above the ability and resolves first.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeathTriggerOfTheCostResolvesBeforeTheAbility(int seats)
    {
        using var game = Game(seats);
        var market = Put(game, game.Alice, Market);
        Put(game, game.Alice, "Zulaport Cutthroat");
        var creature = Put(game, game.Alice, "Grizzly Bears");
        var changes = game.Record<LifeChangedEvent>();

        (await Activate(game, game.Alice, market, creature)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22, "one from the trigger and one from High Market");
        game.Players.Where(p => p != game.Alice).Select(p => p.LifeTotal).Should().AllBeEquivalentTo(19);
        changes.Take(seats - 1).Select(c => c.Player).Should().Contain(game.Bob, "the opponents lose their life first");
        changes[^1].Player.Should().BeSameAs(game.Alice, "High Market's life comes last");
    }

    [Fact]
    public async Task TheFirstAbilityResolvesWhenTheSecondCreatureDiesInResponse()
    {
        using var game = Game();
        var market = Put(game, game.Alice, Market);
        var first = Put(game, game.Alice, "Grizzly Bears");
        var second = Put(game, game.Alice, "Hill Giant");

        (await Activate(game, game.Alice, market, first)).Should().BeTrue();
        game.Leave(second, ZoneType.Graveyard);
        (await Activate(game, game.Alice, market)).Should().BeFalse("High Market is tapped and there is no creature (CR 118.3)");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
    }

    /// <summary>CR 405.5: each activation pays with its own land, the later one resolving first.</summary>
    [Fact]
    public async Task TwoActivationsInARowPayTwoDifferentLands()
    {
        using var game = Game();
        var orb = Put(game, game.Alice, Orb);
        var first = Put(game, game.Alice, "Forest");
        var second = Put(game, game.Alice, "Plains");

        (await Activate(game, game.Alice, orb, first)).Should().BeTrue();
        (await Activate(game, game.Alice, orb, second)).Should().BeTrue("the first is still on the stack");
        game.Services.Stack.Count.Should().Be(2);
        first.Zone.Should().Be(ZoneType.Graveyard);
        second.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(24);
        (await Activate(game, game.Alice, orb)).Should().BeFalse("no land is left");
    }

    /// <summary>"A creature" may be the source itself; "another creature" may not (CR 701.21a, 113.7a).</summary>
    [Fact]
    public async Task ACostOfACreatureMayBeTheSourceAndOfAnotherCreatureMayNot()
    {
        using var game = Game();
        var soothsayer = Put(game, game.Alice, "Thallid Soothsayer");
        var ahriman = Put(game, game.Bob, "Ahriman");
        game.AddMana(game.Alice, "{2}");
        game.AddMana(game.Bob, "{3}");
        var hand = game.Alice.Zones.Hand.Count;

        (await Activate(game, game.Bob, ahriman)).Should().BeFalse("its only creature is the source");
        game.Bob.ManaPool.Total.Should().Be(3);
        (await Activate(game, game.Alice, soothsayer)).Should().BeTrue();
        soothsayer.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(hand + 1);
    }

    /// <summary>CR 118.3, 302.6: a source that is a creature may tap and then be the creature sacrificed.</summary>
    [Fact]
    public async Task ASourceCanPayItsTapAndBeTheSacrifice()
    {
        using var game = Game();
        var frame = new SimpleActivationFamily().From(new SimpleActivationFamily()
            .Read(EmbeddedCardRepository.Shared.GetByName(Market),
                "{T}, Sacrifice a creature: You gain 1 life.")!)!;
        var source = game.Place(game.Alice, (Permanent)Definitions.DefinitionBuild.Build(
            Definitions.CardDefinition.Creature("Living Market", "{1}", 2, 2).WithAbility(frame).Build(), game.Alice));
        source.ClearSummoningSickness();

        (await Activate(game, game.Alice, source)).Should().BeTrue();
        source.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
    }

    [Fact]
    public async Task ATapCostOfANewCreatureWaitsForHaste()
    {
        using var game = Game();
        var attendant = (Permanent)game.Enter(game.Alice, "Silent Attendant");

        (await Activate(game, game.Alice, attendant)).Should().BeFalse("it has not been controlled since the turn began");
        attendant.IsTapped.Should().BeFalse();
        game.Place(game.Alice, "Fervor");
        (await Activate(game, game.Alice, attendant)).Should().BeTrue("haste");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
    }

    [Fact]
    public async Task ANoncreatureSourceTapsTheTurnItArrives()
    {
        using var game = Game();
        var market = (Permanent)game.Place(game.Alice, Market);
        game.Place(game.Alice, "Grizzly Bears");

        (await Activate(game, game.Alice, market)).Should().BeTrue();
    }

    /// <summary>CR 601.2g, 601.2h: a land is tapped for mana and then sacrificed for the same activation.</summary>
    [Fact]
    public async Task AManaSourceMayThenBeTheSacrifice()
    {
        using var game = Game();
        var scout = Put(game, game.Alice, "Cephalid Scout");
        var lands = new[] { "Island", "Island", "Island" }.Select(name => Put(game, game.Alice, name)).ToArray();
        var hand = game.Alice.Zones.Hand.Count;

        (await Activate(game, game.Alice, scout)).Should().BeTrue();
        lands.Count(land => land.Zone == ZoneType.Graveyard).Should().Be(1);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(hand + 1);
    }

    /// <summary>CR 601.2g, 601.2h, 118.3: a permanent a mana ability sacrificed is gone, so another pays the sacrifice; with
    /// none left the ability can't be activated and nothing is paid. A land is tapped for mana and stays to be sacrificed.</summary>
    [Theory]
    [InlineData(2, 0, false)]
    [InlineData(3, 0, true)]
    [InlineData(1, 1, true)]
    public async Task ATreasureSpentForManaIsNotAlsoTheSacrifice(int treasures, int mountains, bool legal)
    {
        using var game = Game();
        var akki = Put(game, game.Alice, "Akki Scrapchomper");
        var sources = new List<ICard>();
        using (game.Game.EnterScope())
            for (var i = 0; i < treasures; i++) sources.Add(Majik.Core.Tokens.TokenFactory.CreateTreasure(game.Alice, game.Services.Zones));
        for (var i = 0; i < mountains; i++) sources.Add(Put(game, game.Alice, "Mountain"));
        game.Script(game.Alice).QueueManaFrom(sources.Take(2).ToArray());
        var hand = game.Alice.Zones.Hand.Count;

        (await Activate(game, game.Alice, akki)).Should().Be(legal);
        akki.IsTapped.Should().Be(legal);
        game.Alice.Zones.Battlefield.Count.Should().Be(1 + (legal ? 0 : treasures + mountains));
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(hand + (legal ? 1 : 0));
    }

    /// <summary>The same with a mana ability that sacrifices a creature for a cost that sacrifices one (CR 601.2g, 118.3).</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task ACreatureSacrificedForManaIsNotAlsoTheSacrifice(int creatures, bool legal)
    {
        using var game = Game();
        var vault = Put(game, game.Alice, Vault);
        var altar = Put(game, game.Alice, "Phyrexian Altar");
        game.Script(game.Alice).QueueManaFrom(altar, altar);
        for (var i = 0; i < creatures; i++) Put(game, game.Alice, "Grizzly Bears");

        (await Activate(game, game.Alice, vault)).Should().Be(legal);
        vault.IsTapped.Should().Be(legal);
        game.Alice.Zones.Graveyard.Count.Should().Be(legal ? creatures : 0);
        game.Services.Stack.Count.Should().Be(legal ? 1 : 0);
    }

    /// <summary>CR 602.5: an effect that forbids activating stops these abilities by the kind of their source, with nothing paid.</summary>
    [Theory]
    [InlineData("Cursed Totem", "Thallid Soothsayer", false)]
    [InlineData("Cursed Totem", Market, true)]
    [InlineData("Damping Matrix", Vault, false)]
    [InlineData("Damping Matrix", Orb, false)]
    [InlineData("Damping Matrix", Market, true)]
    [InlineData("Damping Matrix", "Archivist", false)]
    public async Task AnEffectThatForbidsActivatingIsKept(string lockPiece, string name, bool legal)
    {
        using var game = Game();
        var source = Put(game, game.Alice, name);
        Put(game, game.Bob, lockPiece);
        Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Alice, "Forest");
        game.AddMana(game.Alice, "{2}");
        var battlefield = game.Alice.Zones.Battlefield.Count;

        (await Activate(game, game.Alice, source)).Should().Be(legal);
        if (legal) return;
        game.Alice.Zones.Battlefield.Count.Should().Be(battlefield);
        game.Alice.ManaPool.Total.Should().Be(2);
        source.IsTapped.Should().BeFalse();
    }

    /// <summary>CR 111.7, 704.5d: a sacrificed token is seen dying and then ceases to exist.</summary>
    [Fact]
    public async Task ASacrificedTokenDiesAndCeasesToExist()
    {
        using var game = Game();
        var market = Put(game, game.Alice, Market);
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var token = Majik.Core.Tokens.TokenFactory.CreateCopies(bears, game.Alice, 1, game.Services.Zones).Single();
        Put(game, game.Alice, "Zulaport Cutthroat");

        (await Activate(game, game.Alice, market, token)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22);
        game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty("the token ceases to exist");
    }

    /// <summary>CR 701.21a: only what you control, whoever owns it; it goes to its owner's graveyard.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyACreatureYouControlCanPay(int seats)
    {
        using var game = Game(seats);
        var market = Put(game, game.Alice, Market);
        var lent = ScenarioKit.Steal(game, game.Alice, game.Bob, "Grizzly Bears");

        (await Activate(game, game.Alice, market)).Should().BeFalse("the creature it owns is Bob's to control");
        var borrowed = ScenarioKit.Steal(game, game.Bob, game.Alice, "Hill Giant");
        (await Activate(game, game.Alice, market)).Should().BeTrue();

        lent.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.Zones.Graveyard.GetCards().Should().Contain(borrowed);
        game.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
    }

    /// <summary>CR 614.6, 700.4: with Rest in Peace the cost is paid, and nothing died.</summary>
    [Fact]
    public async Task AnExiledSacrificeStillPaysAndNothingDies()
    {
        using var game = Game();
        var market = Put(game, game.Alice, Market);
        Put(game, game.Alice, "Zulaport Cutthroat");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);

        (await Activate(game, game.Alice, market, bears)).Should().BeTrue();
        bears.Zone.Should().Be(ZoneType.Exile);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21, "High Market's life only");
        game.Bob.LifeTotal.Should().Be(20);
    }

    /// <summary>CR 602.5d: an "Activate only as a sorcery" line waits for the main phase of its controller and an empty
    /// stack.</summary>
    [Fact]
    public async Task ASorceryLineIsRefusedOutsideAMainPhaseAndWithAStack()
    {
        using var game = Game();
        var kitty = Put(game, game.Alice, "Ice Cream Kitty");
        Put(game, game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "{2}");

        game.SetTurn(game.Alice, StepStateType.Upkeep);
        (await Activate(game, game.Alice, kitty)).Should().BeFalse("the upkeep");
        game.SetTurn(game.Alice);
        (await ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob)).Should().NotBeNull();
        (await Activate(game, game.Alice, kitty)).Should().BeFalse("a spell is on the stack");
        await game.ResolveAsync();
        (await Activate(game, game.Alice, kitty)).Should().BeTrue("its controller's main phase and an empty stack");
    }

    /// <summary>CR 602.5b, 400.7: once each turn counts the object, and a new object starts again.</summary>
    [Fact]
    public async Task AOnceEachTurnLineCountsItsObject()
    {
        using var game = Game();
        var frame = new SimpleActivationFamily().From(new SimpleActivationFamily().Read(
            EmbeddedCardRepository.Shared.GetByName("Aggressive Mining"),
            "Sacrifice a land: Draw two cards. Activate only once each turn.")!)!;
        var definition = Definitions.CardDefinition.Artifact("Mine", "{1}").WithAbility(frame).Build();
        Permanent Mine() => game.Place(game.Alice, (Permanent)Definitions.DefinitionBuild.Build(definition, game.Alice));
        var mine = Mine();
        for (var i = 0; i < 3; i++) Put(game, game.Alice, "Forest");

        (await Activate(game, game.Alice, mine)).Should().BeTrue();
        (await Activate(game, game.Alice, mine)).Should().BeFalse("once each turn");
        await game.ResolveAsync();
        game.Leave(mine, ZoneType.Graveyard);
        (await Activate(game, game.Alice, Mine())).Should().BeTrue("a new object");
    }

    /// <summary>CR 800.4a: the ability of a player who leaves leaves with them; another player leaving does not stop it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlayerLeavingWithTheAbilityOnTheStack(bool itsController)
    {
        using var game = Game(4);
        var market = Put(game, game.Alice, Market);
        Put(game, game.Alice, "Grizzly Bears");
        (await Activate(game, game.Alice, market)).Should().BeTrue();

        var leaver = itsController ? game.Alice : game.Carol;
        leaver.LoseLife(20);
        game.CheckStateBasedActions();
        leaver.HasLost.Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(itsController ? 0 : 21);
    }

    /// <summary>CR 121.4, 704.5b: one of two cards is drawn and that player loses.</summary>
    [Fact]
    public async Task ADrawOfTwoWithOneCardLeftLosesAtTheNextCheck()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island"]), new TestSeat(Deck: ScenarioKit.Library));
        var font = Put(game, game.Alice, "Font of Fortunes");
        game.AddMana(game.Alice, "{1}{U}");

        (await Activate(game, game.Alice, font)).Should().BeTrue();
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        game.Alice.HasLost.Should().BeTrue();
        game.Alice.Zones.Hand.GetCards().Select(c => c.Name).Should().Contain("Island");
    }

    /// <summary>CR 707.2: a permanent that is a copy has the ability and pays with itself or another.</summary>
    [Fact]
    public async Task ACopyOfHighMarketHasTheAbility()
    {
        using var game = Game();
        var original = Put(game, game.Bob, Market);
        var copy = Majik.Core.Tokens.TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        Put(game, game.Alice, "Grizzly Bears");

        (await Activate(game, game.Alice, copy)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
    }

    /// <summary>A fork made before the activation, and a fork of that fork, each pay and resolve on their own.</summary>
    [Fact]
    public async Task ForksMadeBeforeTheActivationStaySeparate()
    {
        using var live = Game();
        var market = Put(live, live.Alice, Market);
        var creature = Put(live, live.Alice, "Grizzly Bears");

        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        var forked = fork.State.PlayerFor(live.Alice);
        var nested = SandboxGame.From(fork.State.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        var inner = nested.State.PlayerFor(forked);

        foreach (var (sandbox, player) in new[] { (fork, forked), (nested, inner) })
        {
            using (sandbox.Driver.Open())
            {
                var copy = player.Zones.Battlefield.CardsView.OfType<Permanent>().Single(p => p.Name == Market);
                (await sandbox.Driver.ActAsync(player, new PriorityAction.ActivateAbility(Ability(copy), []))).Should().BeTrue();
                await sandbox.Driver.PriorityRoundAsync();
            }

            player.LifeTotal.Should().Be(21);
        }

        live.Alice.LifeTotal.Should().Be(20);
        market.IsTapped.Should().BeFalse();
        creature.Zone.Should().Be(ZoneType.Battlefield);
        (await Activate(live, live.Alice, market)).Should().BeTrue();
        await live.ResolveAsync();
        live.Alice.LifeTotal.Should().Be(21);
    }

    /// <summary>A copy of the ability on the stack gains the life again and pays nothing (CR 707.10).</summary>
    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=351187082 "
        + "(an activated ability on the stack cannot be copied)")]
    public async Task ACopyOfTheAbilityGainsTheLifeAgainForOneCost()
    {
        using var game = Game();
        var market = Put(game, game.Alice, Market);
        Put(game, game.Alice, "Rings of Brighthearth");
        Put(game, game.Alice, "Wastes");
        Put(game, game.Alice, "Wastes");
        var spare = Put(game, game.Alice, "Grizzly Bears");
        var paid = Put(game, game.Alice, "Young Wolf");

        (await Activate(game, game.Alice, market, paid)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22);
        spare.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>A game saved with the ability on the stack replays to the same position and resolves it.</summary>
    [Theory]
    [InlineData(Market, 21)]
    [InlineData("Cavern Harpy", 19)]
    public async Task ASavedGameReplaysTheAbilityOnTheStack(string name, int life)
    {
        const int seed = 4627;
        LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: [name, "Grizzly Bears"]), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
        GameSnapshot? saved = null;
        string? fingerprint = null;
        table.Observe = prompt =>
        {
            if (saved is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || table.StackCount != 1)
                return;
            saved = live.SaveSnapshot();
            fingerprint = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, Ability(source).Id)));
        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull();

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount).Should().Be(fingerprint);
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        while (restored.LiveStack.Count > 0)
        {
            var command = SnapshotReplayTests.NextCommand(restored, current);
            await restored.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }

        restored.Alice.LifeTotal.Should().Be(life);
        if (name == "Cavern Harpy")
            restored.Alice.Zones.Hand.CardsView.Should().ContainSingle(card => card.Name == name);
    }

    [Fact(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=337494299 "
        + "(a fork cannot copy an activated ability on the stack)")]
    public async Task ForksMadeWithTheAbilityOnTheStackResolveIt()
    {
        using var live = Game();
        var market = Put(live, live.Alice, Market);
        Put(live, live.Alice, "Grizzly Bears");
        (await Activate(live, live.Alice, market)).Should().BeTrue();

        var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.StackCopyIssues.Should().BeEmpty();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        fork.State.PlayerFor(live.Alice).LifeTotal.Should().Be(21);
        live.Alice.LifeTotal.Should().Be(20);
    }

    /// <summary>One life is worth a creature that comes back and not a real one (the bot's trade of #4145).</summary>
    [Fact]
    public void TheBotValuesHighMarketsLifeAgainstTheCreatureItGivesUp()
    {
        int Net(string creature)
        {
            using var game = Game();
            var market = Put(game, game.Alice, Market);
            Put(game, game.Alice, creature);
            return CreatureSacrificeActivationPolicy.Net(Ability(market), game.Alice, game.Players)!.Value;
        }

        Net("Young Wolf").Should().BePositive();
        Net("Grizzly Bears").Should().BeNegative();
    }

    /// <summary>What the bot gives up is its choice: the creature that comes back before the real one.</summary>
    [Fact]
    public void TheBotChoosesTheCreatureThatReturnsAsFodder()
    {
        using var game = Game();
        var market = Put(game, game.Alice, Market);
        Put(game, game.Alice, "Grizzly Bears");
        var wolf = Put(game, game.Alice, "Young Wolf");

        CreatureSacrificeActivationPolicy.Fodder(Ability(market), game.Alice).Should().BeSameAs(wolf);
    }
}
