using System.Text.Json;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CountedCopyInAGameTests
{
    private const string CloneMaster = "Colossal Clone Master";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCopyOfALegendHasTheEntrantsLandCount(int seats)
    {
        using var game = Table(seats);
        var legend = game.Place(game.Alice, "Isamaru, Hound of Konda");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Swamp");
        game.Script(game.Alice).QueueFromPile(cards => Assert.Single(cards, card => ReferenceEquals(card, legend)));

        var clone = await Cast(game, game.Alice, CloneMaster, "5U");

        clone.Zone.Should().Be(ZoneType.Battlefield);
        legend.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.Compute(clone).Name.Should().Be(legend.Name);
        clone.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
        (clone.GetEffectivePower(), clone.GetEffectiveToughness()).Should().Be((2, 2));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyCopiableValuesOfALegendaryTokenAreTaken(int seats)
    {
        using var game = Table(seats);
        var token = TokenFactory.CreateOnBattlefield(new(8, 5, [CardSubtype.Dragon], ["Flying"],
            Supertypes: [CardSupertype.Legendary], Named: "Test Dragon"), game.Alice, game.Services.Zones);
        token.Tap();
        token.Counters.Add(CounterType.PlusOnePlusOne, 2);
        await ResolveCast(game, game.Alice, "Giant Growth", "G", token);
        game.Place(game.Alice, "Forest");
        game.Script(game.Alice).QueueFromPile(_ => token);

        var clone = await Cast(game, game.Alice, CloneMaster, "5U");

        clone.Zone.Should().Be(ZoneType.Battlefield);
        token.Zone.Should().Be(ZoneType.Battlefield);
        game.Services.Effects.Compute(clone).Name.Should().Be("Test Dragon");
        clone.HasEffectiveSupertype(CardSupertype.Legendary).Should().BeFalse();
        clone.IsToken.Should().BeFalse();
        clone.IsTapped.Should().BeFalse();
        clone.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        clone.HasEffectiveKeyword("Flying").Should().BeTrue();
        var copied = CopyEffects.CopiableValuesOf(clone).Spec.Values;
        copied.Power.Should().BeNull("the quoted ability supplies power");
        copied.Toughness.Should().BeNull("the quoted ability supplies toughness");
        Size(clone).Should().Be((1, 1));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheNewDefinitionReplacesTheOldOneAndCopiesOnwardForTheNewController(int seats)
    {
        using var game = Table(seats);
        var other = game.Players[^1];
        var source = game.Place(other, "Tarmogoyf");
        var onlyIsland = game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Forest");
        game.Place(other, "Plains");
        game.Script(game.Alice).QueueFromPile(_ => source);
        var master = await Cast(game, game.Alice, CloneMaster, "5U");
        Size(master).Should().Be((2, 2));

        game.Script(other).QueueFromPile(_ => master);
        var clone = await Cast(game, other, "Clone", "3U");
        Size(clone).Should().Be((1, 1));
        ScenarioKit.Leave(game, source);
        game.Enter(other, "Mountain");
        game.Enter(other, "Plains");
        game.Enter(other, "Swamp");
        Size(clone).Should().Be((3, 3));

        await ResolveCast(game, other, "Cackling Counterpart", "1UU", clone);
        var token = other.Zones.Battlefield.CardsView.OfType<Permanent>().Should().ContainSingle(card => card.IsToken).Subject;
        Size(token).Should().Be((3, 3));

        ScenarioKit.Leave(game, onlyIsland);
        master.ChangeController(other);
        Size(master).Should().Be((3, 3));
        var oldObject = master.Ref;
        ScenarioKit.Leave(game, master, ZoneType.Exile);
        Size(clone).Should().Be((3, 3));
        Size(token).Should().Be((3, 3));

        var giant = game.Place(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(_ => giant);
        await game.Services.Zones.MoveCardAsync(master, ZoneType.Exile, ZoneType.Battlefield,
            ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), null), game.Alice);

        master.Ref.Should().NotBe(oldObject);
        game.Services.Effects.Compute(master).Name.Should().Be("Hill Giant");
        Size(master).Should().Be((1, 1));
        Size(clone).Should().Be((3, 3));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SettingBaseSizeAndPumpingTheCopyAppliesAboveItsDefinition(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Forest");
        var source = game.Place(game.Bob, "Hill Giant");
        game.Script(game.Alice).QueueFromPile(_ => source);
        var clone = await Cast(game, game.Alice, CloneMaster, "5U");

        game.Services.Effects.Register(PtEffects.BecomesPtUntilEndOfTurn(clone, 3, 4));
        clone.Counters.Add(CounterType.PlusOnePlusOne, 1);
        await ResolveCast(game, game.Alice, "Giant Growth", "G", clone);
        game.Enter(game.Alice, "Island");

        Size(clone).Should().Be((7, 8));
        game.Services.Effects.ExpireEndOfTurn();
        Size(clone).Should().Be((3, 3));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntryTriggersAndEntryCountersSeeTheCopiedCreature(int seats)
    {
        using var game = Table(seats, ["Forest", "Mountain", "Swamp"]);
        var companion = game.Place(game.Bob, "Spirited Companion");
        foreach (var land in new[] { "Forest", "Island", "Swamp", "Mountain" })
            game.Place(game.Alice, land);
        game.Place(game.Alice, "Garruk's Uprising");
        var draws = game.Record<CardDrawnEvent>();

        game.Script(game.Alice).QueueFromPile(_ => companion);
        var copy = await Cast(game, game.Alice, CloneMaster, "5U");
        Size(copy).Should().Be((4, 4));
        draws.Should().HaveCount(2, "the copied Companion and Garruk's Uprising both trigger on entry");

        var servant = await game.EnterAsync(game.Bob, "Servant of the Scale");
        game.Script(game.Alice).QueueFromPile(_ => servant);
        var second = await Cast(game, game.Alice, CloneMaster, "5U");
        second.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        Size(second).Should().Be((5, 5));
    }

    [Theory]
    [InlineData(2, "empty")]
    [InlineData(4, "empty")]
    [InlineData(2, "decline")]
    [InlineData(4, "decline")]
    [InlineData(2, "zero lands")]
    [InlineData(4, "zero lands")]
    public async Task ZeroToughnessDiesAfterEntry(int seats, string caseName)
    {
        using var game = Table(seats);
        var candidate = caseName == "empty" ? null : game.Place(game.Bob, "Hill Giant");
        var asked = false;
        if (caseName != "zero lands") game.Place(game.Alice, "Forest");
        game.Script(game.Alice).QueueFromPile(options =>
        {
            asked = true;
            options.Should().Equal(candidate!);
            return caseName == "decline" ? null : candidate;
        });

        var clone = await Cast(game, game.Alice, CloneMaster, "5U");

        asked.Should().Be(caseName != "empty");
        clone.Zone.Should().Be(ZoneType.Graveyard);
        clone.Name.Should().Be(CloneMaster);
        clone.PrintedPowerToughness.Should().Be((0, 0));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureEnteringInTheSameBatchIsNotOffered(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Island");
        var companion = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var clone = game.Place(game.Alice, CloneMaster, ZoneType.Graveyard);
        var asked = false;
        game.Script(game.Alice).QueueFromPile(_ => { asked = true; return companion; });

        await game.Services.Zones.MoveCardsToAsync(
            [new(companion, ZoneType.Battlefield), new(clone, ZoneType.Battlefield)],
            new ResolutionContext(game.Alice, null, game.Context(game.Alice), []));
        game.CheckStateBasedActions();

        asked.Should().BeFalse();
        clone.Zone.Should().Be(ZoneType.Graveyard);
        companion.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task BothBotsPreferRetainedAbilitiesToTheOriginalSize(int seats, bool mainBot)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Island");
        game.Place(game.Bob, "Craw Wurm");
        var crow = game.Place(game.Bob, "Storm Crow");
        if (seats == 4)
        {
            game.Script(game.Bob).QueueFromPile(_ => crow);
            await Cast(game, game.Bob, "Clone", "3U");
            ScenarioKit.Leave(game, crow);
        }
        game.SetTurn(game.Alice);
        var clone = (Permanent)await ScenarioKit.Cast(game, game.Alice, CloneMaster, "5U");
        game.SetAgent(game.Alice, mainBot ? new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false)) : new HeuristicBotAgent());

        await game.ResolveAsync();

        game.Services.Effects.Compute(clone).Name.Should().Be("Storm Crow");
        Size(clone).Should().Be((2, 2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsRankAbilitiesAsTheyAreAtTheCopyOffer(bool mainBot)
    {
        using var game = Table(2);
        game.Place(game.Alice, "Island");
        var crow = (Permanent)game.Place(game.Bob, "Storm Crow");
        var wurm = (Permanent)game.Place(game.Bob, "Craw Wurm");
        game.Services.Effects.Register(AbilityEffects.LoseAll(crow));
        await ResolveCast(game, game.Bob, "Flight", "U", wurm);
        crow.HasEffectiveKeyword("Flying").Should().BeFalse();
        wurm.HasEffectiveKeyword("Flying").Should().BeTrue();

        game.SetTurn(game.Alice);
        var clone = (Permanent)await ScenarioKit.Cast(game, game.Alice, CloneMaster, "5U");
        game.SetAgent(game.Alice, mainBot ? new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false)) : new HeuristicBotAgent());
        await game.ResolveAsync();

        game.Services.Effects.Compute(clone).Name.Should().Be("Craw Wurm");
        Size(clone).Should().Be((1, 1));
        clone.HasEffectiveKeyword("Flying").Should().BeFalse("the Aura is a separate effect");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACastForkedBeforeTheChoiceResolvesIndependently(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Island");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var original = (Permanent)await ScenarioKit.Cast(game, game.Alice, CloneMaster, "5U");
        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var choice = new ScriptedAgent { PlainAnswers = true };
        choice.QueueFromPile(cards => Assert.Single(cards, card => ReferenceEquals(card, fork.State.CardMap[bear.InstanceId])));

        using (fork.Game.EnterScope())
            await fork.Game.Services.Resolver.ResolveTopAsync(fork.Game.Services.Stack, _ => choice);

        var copy = (Permanent)fork.State.CardMap[original.InstanceId];
        fork.Game.Services.Effects.Compute(copy).Name.Should().Be("Grizzly Bears");
        Size(copy).Should().Be((1, 1));
        original.Zone.Should().Be(ZoneType.Stack);
        game.Script(game.Alice).QueueFromPile(_ => null);
        await game.ResolveAsync();
        original.Zone.Should().Be(ZoneType.Graveyard);
        copy.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ADepartedSeatProvidesNoCandidatesAtResolution()
    {
        using var game = Table(4);
        var leaving = game.Players[^1];
        game.Place(game.Alice, "Forest");
        var leavingCard = game.Place(leaving, "Craw Wurm");
        var stayingCard = game.Place(game.Bob, "Grizzly Bears");
        var clone = (Permanent)await ScenarioKit.Cast(game, game.Alice, CloneMaster, "5U");
        _ = game.Game.ConcedeWhenNextChecked(leaving);
        game.CheckStateBasedActions();
        game.Script(game.Alice).QueueFromPile(cards =>
        {
            cards.Should().Equal(stayingCard);
            return stayingCard;
        });

        await game.ResolveAsync();

        leavingCard.Zone.Should().NotBe(ZoneType.Battlefield);
        game.Services.Effects.Compute(clone).Name.Should().Be("Grizzly Bears");
        Size(clone).Should().Be((1, 1));
    }

    [Fact]
    public async Task AConcessionWhileTheChoiceIsOpenRemovesTheDepartedCard()
    {
        using var game = Table(4);
        var leaving = game.Players[^1];
        game.Place(game.Alice, "Forest");
        var leavingCard = game.Place(leaving, "Craw Wurm");
        var stayingCard = game.Place(game.Bob, "Grizzly Bears");
        Task? departure = null;
        game.Script(game.Alice).QueueFromPile(options =>
        {
            options.Should().Contain(leavingCard);
            departure = game.Game.ConcedeWhenNextChecked(leaving);
            return leavingCard;
        });
        game.Script(game.Alice).QueueFromPile(options => Assert.Single(options, card => ReferenceEquals(card, stayingCard)));

        var clone = await Cast(game, game.Alice, CloneMaster, "5U");
        await departure!.WaitAsync(HangGuard.Bound);

        game.Services.Effects.Compute(clone).Name.Should().Be("Grizzly Bears");
        Size(clone).Should().Be((1, 1));
    }

    [Fact]
    public async Task AFullTableOffersEachOfAHundredCreaturesOnce()
    {
        using var game = Table(4);
        game.Place(game.Alice, "Island");
        var creatures = game.Players.SelectMany(player =>
            Enumerable.Range(0, 25).Select(_ => game.Place(player, "Grizzly Bears"))).ToArray();
        var asked = 0;
        game.Script(game.Alice).QueueFromPile(cards =>
        {
            asked++;
            cards.Should().BeEquivalentTo(creatures);
            return creatures[^1];
        });

        var clone = await Cast(game, game.Alice, CloneMaster, "5U");

        asked.Should().Be(1);
        Size(clone).Should().Be((1, 1));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheOpenChoiceReplaysWithTheSameObjectsAndSize(int seats)
    {
        var table = Position();
        using var facade = table.Facade;
        GameSnapshot? saved = null;
        PromptDto? asked = null;
        string? fingerprint = null;
        ObjectRef? entered = null;
        var master = (Permanent)table.Alice.Zones.Hand.GetCards().Single(card => card.Name == CloneMaster);
        table.ChoiceAnswer = prompt =>
        {
            if (prompt.Label?.Contains("enter as a copy", StringComparison.Ordinal) != true) return null;
            asked = prompt;
            saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()));
            return CopyTheBear(prompt);
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(master), () =>
        {
            fingerprint = Fingerprint(facade);
            entered = master.Ref;
            return null;
        }));

        table.Problems.Should().BeEmpty();
        fingerprint.Should().NotBeNull();
        saved.Should().NotBeNull();
        Size(master).Should().Be((2, 2));
        var (restored, open, held) = await Restore();
        using var replay = restored;
        open.Label.Should().Be(asked!.Label);
        open.ChoiceView.Should().BeEquivalentTo(asked.ChoiceView);
        CopyTheBear(open).Should().BeEquivalentTo(CopyTheBear(asked));
        await replay.SubmitAsync(CopyTheBear(open) with { PlayerId = open.PlayerId }).WaitAsync(HangGuard.Bound);

        held.Ref.Should().Be(entered);
        Size(held).Should().Be((2, 2));
        Fingerprint(replay).Should().Be(fingerprint);

        var (forked, alternate, declined) = await Restore();
        using var fork = forked;
        await fork.SubmitAsync(new ChoiceCommand(alternate.ChoiceView!.Kind, []) { PlayerId = alternate.PlayerId })
            .WaitAsync(HangGuard.Bound);
        declined.Zone.Should().Be(ZoneType.Graveyard);
        held.Zone.Should().Be(ZoneType.Battlefield);
        Size(held).Should().Be((2, 2));

        async Task<(GameFacade Game, PromptDto Prompt, Permanent Card)> Restore()
        {
            var prompts = new List<PromptDto>();
            Permanent? card = null;
            var game = await GameFacade.FromSnapshot(saved!, () => Position().Facade, onFacadeCreated: made =>
            {
                card = (Permanent)made.Seats[0].Zones.Hand.GetCards().Single(candidate => candidate.Name == CloneMaster);
                made.SubscribePrompts(prompt => { lock (prompts) prompts.Add(prompt); });
            }).WaitAsync(HangGuard.Bound);
            lock (prompts) return (game, prompts[^1], card!);
        }

        LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(352985343));
            var alice = new Seat(Hand: [CloneMaster], Battlefield: ["Island", "Island", "Forest", "Forest", "Island", "Island"]);
            var bob = new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"]);
            var made = seats == 4 ? LiveTable.Create(alice, bob, new(), new()) : LiveTable.Create(alice, bob);
            made.KeepOpeningHands = true;
            return made;
        }

        static ChoiceCommand CopyTheBear(PromptDto prompt) => new(prompt.ChoiceView!.Kind,
            [prompt.ChoiceOptions?.Single(option => option.Label == "Grizzly Bears").Id
                ?? prompt.Candidates!.Single(card => card.Name == "Grizzly Bears").InstanceId]);

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static (int, int) Size(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());

    private static TestGame Table(int seats, string[]? deck = null) =>
        new(new TestSeat(Deck: deck), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static async Task<Permanent> Cast(TestGame game, Player player, string name, string mana) =>
        (Permanent)await ResolveCast(game, player, name, mana);

    private static async Task<Card> ResolveCast(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        game.SetTurn(player);
        var card = await ScenarioKit.Cast(game, player, name, mana, targets);
        await game.ResolveAsync();
        return card;
    }
}
