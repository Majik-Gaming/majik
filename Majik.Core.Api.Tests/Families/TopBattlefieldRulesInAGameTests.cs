using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Short libraries, replaced entries, copies, departures, private looks, and both bots' single picks.")]
public sealed class TopBattlefieldRulesInAGameTests
{
    private static TestGame Table(int seats, params string[] deck) =>
        new(new(Deck: deck), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static string[] Names(IZone zone) => zone.GetCards().Select(card => card.Name).ToArray();

    /// <summary>CR 609.3, 704.5b. Looking at fewer cards than the number is no draw: everything there is taken into account.</summary>
    [Theory]
    [InlineData("Collected Company", "{3}{G}", null, "Grizzly Bears", "Shock")]
    [InlineData("Genesis Wave", "{5}{G}{G}{G}", 5, "Grizzly Bears", "Shock")]
    [InlineData("Collected Company", "{3}{G}", null)]
    [InlineData("Genesis Wave", "{5}{G}{G}{G}", 5)]
    [InlineData("Genesis Wave", "{G}{G}{G}", 0, "Grizzly Bears", "Shock")]
    public async Task AShortLibraryOrAnXOfZeroGivesWhatThereIs(string name, string cost, int? x, params string[] deck)
    {
        using var game = Table(2, deck);
        var player = game.Alice;
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN ? request.Candidates.ToArray() : null;

        if (x is { } announced) await ScenarioKit.CastForX(game, player, game.Place(player, name, ZoneType.Hand), announced, cost);
        else await ScenarioKit.Cast(game, player, name, cost);
        await game.ResolveAsync();

        var found = deck.Length > 0 && x != 0;
        Names(player.Zones.Battlefield).Should().Equal(found ? ["Grizzly Bears"] : []);
        Names(player.Zones.Library).Should().Equal(!found ? deck : name == "Collected Company" ? ["Shock"] : []);
        player.HasLost.Should().BeFalse();
    }

    /// <summary>CR 603.6a, 704.5j. The legend rule waits until both are there, and each arrival sees the other ones.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WaveLetsTwoLegendsEnterTogetherAndEveryArrivalCounts(int seats)
    {
        using var game = Table(seats, "Isamaru, Hound of Konda", "Isamaru, Hound of Konda", "Soul Warden", "Plated Geopede", "Forest", "Shock");
        var player = game.Alice;
        var moves = game.Record<CardMovedEvent>();
        game.Script(player).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN
            && request.Candidates.OfType<ICard>().All(card => card.Zone == ZoneType.Library) ? request.Candidates.ToArray() : null;
        var life = player.LifeTotal;

        await ScenarioKit.CastForX(game, player, game.Place(player, "Genesis Wave", ZoneType.Hand), 6, "{6}{G}{G}{G}");
        await game.ResolveAsync();

        var entries = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Battlefield).ToArray();
        entries.Should().HaveCount(5);
        entries.Should().OnlyContain(move => ReferenceEquals(move.Simultaneous, entries[0].Simultaneous));
        Names(player.Zones.Battlefield).Count(name => name == "Isamaru, Hound of Konda").Should().Be(1);
        player.LifeTotal.Should().Be(life + 3, "Soul Warden sees the three other creatures that entered with it");
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == "Plated Geopede")
            .GetEffectivePower().Should().Be(3, "the land that entered with it is its landfall");
    }

    /// <summary>CR 608.2c, 614.6. "If you don't" asks what entered, not what was chosen.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PlanarGenesisGivesTheHandCardWhenItsLandWentElsewhere(int seats)
    {
        using var game = Table(seats, "Forest", "Opt", "Shock", "Mountain", "Island");
        var player = game.Alice;
        var land = player.Zones.Library.CardsView[0];
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.ToZone == ZoneType.Battlefield && move.Card == land,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        game.Script(player).QueueLibraryPick(options => options.Single(card => card == land));
        game.Script(player).QueueLibraryPick(options => options.Single(card => card.Name == "Shock"));

        await ScenarioKit.Cast(game, player, "Planar Genesis", "{G}{U}");
        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Exile);
        Names(player.Zones.Hand).Should().Equal("Shock");
        Names(player.Zones.Library)[0].Should().Be("Island");
        Names(player.Zones.Library).Should().BeEquivalentTo(["Island", "Opt", "Mountain"]);
    }

    /// <summary>CR 707.10. The copy's controller looks at their own library and the cards enter under their control.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfWaveUsesTheLibraryOfItsController(int seats)
    {
        using var game = new TestGame(new(Deck: ["Hill Giant", "Forest", "Shock"]), new(Deck: ["Grizzly Bears", "Island", "Opt"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        foreach (var seat in new[] { game.Alice, game.Bob })
            game.Script(seat).OtherDeclarativeChoice = request => request.Kind == ChoiceKind.PickN ? request.Candidates.ToArray() : null;

        await ScenarioKit.CastForX(game, game.Alice, game.Place(game.Alice, "Genesis Wave", ZoneType.Hand), 2, "{2}{G}{G}{G}");
        await ScenarioKit.CopyAndResolve(game, game.Bob, []);

        Names(game.Bob.Zones.Battlefield).Should().BeEquivalentTo(["Grizzly Bears", "Island"]);
        Names(game.Bob.Zones.Library).Should().Equal("Opt");
        Names(game.Alice.Zones.Battlefield).Should().Equal("Forest");
        game.Alice.Zones.Graveyard.CardsView.Should().Contain(card => card.Name == "Hill Giant");
    }

    /// <summary>CR 202.3b, 202.3e, 712.8a. X is 0 in the library and a double-faced card counts and qualifies by its front.</summary>
    [Fact]
    public async Task CompanyOffersACardByItsFrontFaceAndCountsXAsZero()
    {
        using var game = Table(2, "Walking Ballista", "Kazandu Mammoth // Kazandu Valley", "Hill Giant", "Forest", "Opt", "Shock");
        var player = game.Alice;
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);

        await ScenarioKit.Cast(game, player, "Collected Company", "{3}{G}");
        await game.ResolveAsync();
        await ScenarioKit.Cast(game, player, "Cartographer's Survey", "{3}{G}");
        await game.ResolveAsync();

        var picks = decisions.Entries.Select(entry => entry.Decision).OfType<ChooseSome<ICard>>().ToArray();
        picks[0].Options.Select(card => card.Name.Split(" // ")[0]).Should().Equal("Walking Ballista", "Kazandu Mammoth");
        picks[1].Options.Should().OnlyContain(card => card.Name == "Forest", "a spell with a land on its back is no land card");
    }

    /// <summary>CR 208.2a, 604.3. A power that the card's own ability sets is known in the library.</summary>
    [Theory]
    [InlineData(5, true)]
    [InlineData(4, false)]
    public async Task MayaelReadsAPowerSetByTheCardItself(int inGraveyards, bool offered)
    {
        using var game = Table(2, "Lord of Extinction", "Hill Giant", "Forest", "Opt", "Shock", "Island");
        var player = game.Alice;
        for (var i = 0; i < inGraveyards; i++) game.Place(game.Bob, "Mountain", ZoneType.Graveyard);
        var mayael = (Permanent)game.Place(player, "Mayael the Anima");
        mayael.ClearSummoningSickness();
        game.AddMana(player, "{3}{R}{G}{W}");

        (await game.ActivateAsync(player, mayael.Abilities.OfType<Majik.Core.Abilities.IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        Names(player.Zones.Battlefield).Contains("Lord of Extinction").Should().Be(offered);
    }

    /// <summary>CR 205.4e. The restriction is on both kinds of spell.</summary>
    [Fact]
    public async Task ALegendaryInstantAlsoNeedsALegendaryCreatureOrPlaneswalker()
    {
        using var game = Table(2);
        var spell = game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Instant("Legendary Instant Fixture", "{G}")
            .WithSupertype(Majik.Core.Cards.Types.CardSupertype.Legendary)
            .WithSpell(new SpellDef(default, new EffectDef.GainLife(new QuantityDef.Fixed(1)))).Build(), game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "{G}");
        (await game.CastAsync(game.Alice, spell)).Should().BeFalse();
        game.Place(game.Alice, "Isamaru, Hound of Konda");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
    }

    /// <summary>CR 508.4, 800.4a. The entrant's defender is chosen as it enters, also after the attacked player has left.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JetsEntrantCanAttackAnotherPlayerAfterTheAttackedOneLeft(bool leaves)
    {
        using var game = Table(4, "Forest", "Grizzly Bears", "Opt", "Shock", "Mountain", "Island", "Swamp");
        var player = game.Alice;
        var jet = (Permanent)game.Place(player, "Jet, Rebel Leader");
        jet.ClearSummoningSickness();
        var offered = new List<object>();
        game.Script(player).QueueLibraryPick(options =>
        {
            if (leaves) game.Game.Leave(game.Bob, LeaveReason.Conceded);
            return options.Single();
        });
        game.Script(player).OtherDeclarativeChoice = request =>
        {
            if (request.Candidates.OfType<Player>().FirstOrDefault() is null) return null;
            offered.AddRange(request.Candidates);
            return [game.Players[3]];
        };
        game.Script(player).QueueAttackers(new CombatPlan([new AttackerDeclaration(jet, game.Bob)]));
        var damage = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(player);

        offered.Should().Equal(leaves ? [game.Carol, game.Players[3]] : [game.Bob, game.Carol, game.Players[3]]);
        damage.Single(hit => ((ICard)hit.Source!).Name == "Grizzly Bears").TargetInstanceId.Should().Be(game.Players[3].Id);
    }

    /// <summary>CR 508.4. An attacking entry moves its one card alone, so a wording that moves more with it stays unread.</summary>
    [Fact]
    public void AnAttackingEntryWithAnythingElseInItsEventIsNotRead()
    {
        const string words = "Look at the top five cards of your library. You may put a creature card from among them onto the battlefield tapped and attacking";
        TopBattlefieldPhrase.Read(words + ". Put the rest on the bottom of your library in a random order", default).Should().NotBeNull();
        TopBattlefieldPhrase.Read(words + " and the rest into your graveyard", default).Should().BeNull();
        TopBattlefieldPhrase.Read(words + ". If you don't, put a card from among them into your hand. Put the rest into your graveyard", default)
            .Should().BeNull();
    }

    /// <summary>CR 202.3. The screen of the player who chooses is told the total.</summary>
    [Fact]
    public void ThePromptCarriesATotalManaValueOnlyWhenThereIsOne()
    {
        using var game = Table(2, "Grizzly Bears", "Hill Giant");
        var cards = game.Alice.Zones.Library.CardsView.ToArray();
        int? Total(LibraryManaBudget? budget)
        {
            var agent = new RemoteAgent(game.Alice);
            _ = agent.ChooseAsync(null!, new ChoiceRequest(ChoiceKind.PickN, "", Min: 0, Max: 2, Candidates: cards)
                { Shown = cards, LibraryManaBudget = budget });
            agent.PendingPayload!.LibraryView!.Should().HaveCount(2);
            return agent.PendingPayload.ChoiceView!.TotalManaValue;
        }

        Total(new LibraryManaBudget(6)).Should().Be(6);
        Total(null).Should().BeNull();
    }

    /// <summary>CR 701.20e. At four seats the one who looks sees all of the cards and which can be taken. Nobody else learns
    /// one that stayed hidden, from a view, an event, a prompt or a saved game, and a replay puts the rest in the same order.</summary>
    [Theory]
    [InlineData("Elvish Rejuvenator", 5)]
    [InlineData("Cartographer's Survey", 7)]
    public async Task ALookAtFourSeatsStaysPrivateAndReplays(string name, int count)
    {
        const int seed = 471591;
        GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(), new Seat(Hand: [name],
            Battlefield: ["Forest", "Forest", "Forest", "Forest"],
            Library: [.. Enumerable.Repeat(new[] { "Dark Ritual", "Forest", "Shock" }, 9).SelectMany(row => row)],
            Wastes: 0)).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var chooser = live.Seats[3];
        var others = live.Seats.Take(3).Select(seat => seat.Id).ToArray();
        var told = new List<string>();
        using var events = live.SubscribeEnvelopes(sent => told.AddRange(others.Select(id =>
            JsonSerializer.Serialize(sent.PerPlayer?.GetValueOrDefault(id) ?? sent.Public))));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));
        var spell = chooser.Zones.Hand.CardsView.Single(card => card.Name == name).InstanceId;
        var prompt = await Next(prompts);
        while (prompt.LibraryView is null)
        {
            var option = prompt.PlayerId != chooser.Id ? null
                : prompt.LegalActions?.CastOptions?.FirstOrDefault(cast => cast.CardInstanceId == spell);
            prompt = await Answer(live, prompts, prompt, option is null ? Default(live, prompt)
                : new CastSpellCommand(spell, [], null, null, option.Id));
        }

        var shown = chooser.Zones.Library.CardsView.Take(count).ToArray();
        prompt.PlayerId.Should().Be(chooser.Id);
        prompt.LibraryView!.Select(card => card.InstanceId).Should().Equal(shown.Select(card => card.InstanceId));
        prompt.Candidates!.Select(card => card.Name).Should().OnlyContain(card => card == "Forest").And.NotBeEmpty();
        foreach (var seat in live.Seats.Take(3))
            live.GetStateFor(seat.Id)!.Players.Single(row => row.Id == chooser.Id).Library.Cards
                .Should().OnlyContain(card => card.InstanceId == Guid.Empty);
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        save.State.Players.Single(row => row.Id == chooser.Id).Library.Cards.Should().OnlyContain(card => card.InstanceId == Guid.Empty);

        var first = await Finish(live, prompts, prompt);
        told.Should().NotBeEmpty().And.NotContain(text => text.Contains("Dark Ritual") || text.Contains("Shock"));
        var again = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(save, Position,
            game => game.SubscribePrompts(p => again.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(again);
        while (again.Reader.TryRead(out var next)) restored = next;
        restored.LibraryView!.Select(card => card.InstanceId).Should().Equal(shown.Select(card => card.InstanceId));
        (await Finish(replay, again, restored)).Should().Equal(first);
    }

    private static async Task<Guid[]> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var land = prompt.Candidates![0].InstanceId;
        GameCommand answer = prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)) ? new ChooseLibraryPickCommand(land)
            : new ChoiceCommand(prompt.ChoiceView!.Kind, [land]);
        prompt = await Answer(game, prompts, prompt, answer);
        while (!game.LiveStack.IsEmpty) prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        game.Seats[3].Zones.Battlefield.CardsView.Should().Contain(card => card.InstanceId == land);
        return [.. game.Seats[3].Zones.Library.CardsView.Select(card => card.InstanceId)];
    }

    private static GameCommand Default(GameFacade game, PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
        ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    /// <summary>Both bots take the best card that helps, never a second copy of a legend they have.</summary>
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsUseKinnanAtTheEndStepAndSkipTheLegendTheyHave(bool client, int seats)
    {
        using var game = Table(seats, "Isamaru, Hound of Konda", "Grizzly Bears", "Spined Wurm", "Forest", "Shock",
            "Island", "Island", "Island", "Island", "Island", "Island", "Island", "Island", "Island", "Island", "Island", "Island");
        var player = game.Alice;
        game.Place(player, "Kinnan, Bonder Prodigy");
        game.Place(player, "Isamaru, Hound of Konda");
        for (var i = 0; i < 6; i++) game.Place(player, "Forest");
        game.Place(player, "Island");
        game.SetAgent(player, Bot(client, player));
        var last = game.Players[^1];
        game.SetTurn(last, StepStateType.PreCombatMain);

        await game.ResolveAsync();
        Names(player.Zones.Library).Should().HaveCount(17);
        await game.BeginStepAsync(StepStateType.End);

        Names(player.Zones.Battlefield).Should().Contain("Spined Wurm");
        Names(player.Zones.Library).Should().HaveCount(16);
    }

    private static IPlayerAgent Bot(bool client, Player player) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 37)) : new HeuristicBotAgent();
}
