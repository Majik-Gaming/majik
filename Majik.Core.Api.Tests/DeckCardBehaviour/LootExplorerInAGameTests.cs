using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(AdditionalLandPlayStaticFamily.FamilyName, LandCountCreatureSelectionFamily.FamilyName)]
public sealed class LootExplorerInAGameTests
{
    private const string Loot = "Loot, Exuberant Explorer";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Loot;

    [Theory]
    [InlineData("{0}", true)]
    [InlineData("2+ | Flying\n{0}", false)]
    [InlineData("Choose one —\n• {0}", false)]
    [InlineData("This creature has “\n{0}\n”", false)]
    [InlineData("This creature has \"\n{0}\n\"", false)]
    public void ReadersRequireAnOrdinaryPrintedParagraph(string template, bool supported)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(Loot)!.OracleText!.Split('\n');
        WholeLineFamily[] families = [new AdditionalLandPlayStaticFamily(), new LandCountCreatureSelectionFamily()];
        for (var i = 0; i < families.Length; i++)
        {
            var line = printed[i];
            var card = new CardEntity { Name = Loot, TypeLine = "Legendary Creature — Beast Noble", OracleText = string.Format(template, line) };
            var reading = families[i].Read(card, line);

            Assert.Equal(supported, reading is not null);
            if (reading is not null) Assert.Equal(line, families[i].TryRender(reading));
        }
    }

    [Fact]
    public async Task LosingTheStaticAbilityRemovesTheExtraLandPlayAfterOneWasUsed()
    {
        using var game = new TestGame(playersGame: true);
        var player = game.Alice;
        var loot = (Permanent)game.Place(player, Loot);
        var first = game.Place(player, "Forest", ZoneType.Hand);
        var second = game.Place(player, "Forest", ZoneType.Hand);
        Assert.True(await Play(game, player, first));
        Assert.Equal(2, game.Services.LandDrops.EffectiveMaxLandDropsThisTurn(player));

        game.Services.Effects.Register(AbilityEffects.LoseAll(loot));

        Assert.Equal(1, game.Services.LandDrops.EffectiveMaxLandDropsThisTurn(player));
        Assert.False(await Play(game, player, second));
        Assert.Contains(second, player.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task TheStaticPermissionFollowsItsSourceAndMaterializesOnCopies()
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true);
        var loot = (Permanent)game.Place(game.Alice, Loot);
        var fourthSeat = game.Game.PlayersAsSetUp[3];
        var drops = game.Services.LandDrops;
        var context = ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), chosenTargets: null);
        var copy = Assert.Single(await TokenFactory.CreateCopiesAsync(loot, game.Bob, context));
        Assert.Equal(2, drops.EffectiveMaxLandDropsThisTurn(game.Alice));
        Assert.Equal(2, drops.EffectiveMaxLandDropsThisTurn(game.Bob));

        game.Services.Effects.Register(ControlEffects.Gain(loot, fourthSeat));
        Assert.Equal(1, drops.EffectiveMaxLandDropsThisTurn(game.Alice));
        Assert.Equal(1, drops.EffectiveMaxLandDropsThisTurn(game.Carol));
        Assert.Equal(2, drops.EffectiveMaxLandDropsThisTurn(fourthSeat));

        game.Leave(copy, ZoneType.Exile);
        Assert.Equal(1, drops.EffectiveMaxLandDropsThisTurn(game.Bob));
        Assert.Equal(2, drops.EffectiveMaxLandDropsThisTurn(fourthSeat));
    }

    [Fact]
    public async Task ANewPermissionCountsUsedPlaysAndSurvivesTheTurnResetAndAFork()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest"]), new(Deck: ["Island", "Island"]));
        var player = game.Alice;
        var hands = Enumerable.Range(0, 4).Select(_ => game.Place(player, "Wastes", ZoneType.Hand)).ToArray();
        Assert.True(await Play(game, player, hands[0]));
        Assert.False(await Play(game, player, hands[1]));
        game.Place(player, Loot);

        var fork = Fork(game, 416);
        var forked = fork.State.PlayerFor(player);
        Assert.Equal(1, fork.LandDrops.DropsUsedThisTurn(forked));
        using (fork.Driver.Open())
        {
            Assert.True(await fork.Driver.ActAsync(forked, new PriorityAction.PlayLand(fork.State.CardMap[hands[1].InstanceId])));
            Assert.False(await fork.Driver.ActAsync(forked, new PriorityAction.PlayLand(fork.State.CardMap[hands[2].InstanceId])));
        }
        Assert.True(await Play(game, player, hands[1]));
        Assert.False(await Play(game, player, hands[2]));
        await game.RunTurnAsync(game.Bob, turn: 2);
        game.SetTurn(game.Bob, turn: 2);
        Assert.False(await Play(game, player, hands[2]));
        await game.RunTurnAsync(player, turn: 3);
        game.SetTurn(player, turn: 3);
        Assert.Equal(0, game.Services.LandDrops.DropsUsedThisTurn(player));
        Assert.True(await Play(game, player, hands[2]));
        Assert.True(await Play(game, player, hands[3]));
    }

    [Fact]
    public async Task AQueuedActivationUsesItsOwnControllerAfterLootChangesControl()
    {
        using var game = new TestGame(playersGame: true);
        var loot = (Permanent)game.Place(game.Alice, Loot);
        var aliceTop = game.Place(game.Alice, "Memnite", ZoneType.Library);
        var bobTop = game.Place(game.Bob, "Ornithopter", ZoneType.Library);
        var aliceChoices = game.Script(game.Alice);
        aliceChoices.QueueLibraryPick(cards => Assert.Single(cards));
        await Activate(game, game.Alice, loot);
        game.Services.Effects.Register(ControlEffects.Gain(loot, game.Bob));
        Assert.Same(game.Bob, loot.Controller);

        await game.ResolveAsync();

        Assert.Contains(aliceTop, game.Alice.Zones.Battlefield.GetCards());
        Assert.Contains(bobTop, game.Bob.Zones.Library.GetCards());
        Assert.Same(aliceTop, Assert.Single(Assert.Single(aliceChoices.LibraryPicksSeen).Candidates));
        Assert.Empty(game.Script(game.Bob).LibraryPicksSeen);
    }

    [Fact]
    public async Task AChosenCardIsRevealedBeforeItEnters()
    {
        using var game = new TestGame(playersGame: true);
        var loot = (Permanent)game.Place(game.Alice, Loot);
        var selected = game.Place(game.Alice, "Memnite", ZoneType.Library);
        var other = game.Place(game.Alice, "Wastes", ZoneType.Library);
        var reveals = game.Record<CardRevealedEvent>();
        game.Script(game.Alice).QueueLibraryPick(cards => Assert.Single(cards));
        await Activate(game, game.Alice, loot);

        await game.ResolveAsync();

        Assert.Same(selected, Assert.Single(reveals).Card);
        Assert.Null(reveals[0].Viewers);
        Assert.Equal(ZoneType.Library, reveals[0].From);
        Assert.Contains(selected, game.Alice.Zones.Battlefield.GetCards());
        Assert.Same(other, Assert.Single(game.Alice.Zones.Library.GetCards()));
    }

    [Fact]
    public async Task ItUsesTheCurrentEffectiveLandCountAndAwaitsTheRevealedCreaturesChoice()
    {
        using var game = new TestGame(seed: 342);
        var owner = game.Alice;
        var loot = (Permanent)game.Place(owner, Loot);
        game.Place(owner, "Forest");
        game.Place(owner, "Forest");
        var converter = (Permanent)game.Place(owner, "Sol Ring");
        string[] names = ["Memnite", "Adaptive Automaton", "Hill Giant", "Wastes", "Ornithopter", "Forest", "Plains", "Island"];
        var cards = names.Select(name => game.Place(owner, name, ZoneType.Library)).ToArray();
        var selected = cards[1];
        var expectedCandidates = new[] { cards[0], selected, cards[4] };
        var reveals = game.Record<CardRevealedEvent>();
        var script = game.Script(owner);
        script.QueueLibraryPick(eligible =>
        {
            Assert.Empty(reveals);
            return eligible.Single(card => ReferenceEquals(card, selected));
        });
        script.QueueChoice(options =>
        {
            Assert.Same(selected, Assert.Single(reveals).Card);
            Assert.Equal(ZoneType.Library, selected.Zone);
            return [options.Single(option => option.ToString() == "Beast")];
        });
        await Activate(game, owner, loot);
        game.Services.Effects.Register(TypeEffects.AddType(converter, CardType.Land));

        await game.ResolveAsync();

        Assert.Equal(expectedCandidates, Assert.Single(script.LibraryPicksSeen).Candidates);
        Assert.Equal("Beast", CreatureTypes.ChosenFor(selected));
        Assert.Contains(selected, owner.Zones.Battlefield.GetCards());
        Assert.Same(selected, Assert.Single(reveals).Card);
        Assert.Equal(cards.Skip(6), owner.Zones.Library.CardsView.Take(2));
        Assert.Equal(cards.Take(6).Where(card => !ReferenceEquals(card, selected)).Select(card => card.InstanceId).Order(),
            owner.Zones.Library.CardsView.Skip(2).Select(c => c.InstanceId).Order());
    }

    [Fact]
    public async Task DecliningInIndependentForksBottomsOnlyTheLookedAtCardsInTheSameSeededOrder()
    {
        using var live = new TestGame(seed: 342);
        var loot = (Permanent)live.Place(live.Alice, Loot);
        string[] names = ["Memnite", "Ornithopter", "Hill Giant", "Wastes", "Forest", "Mountain", "Plains", "Island"];
        var cards = names.Select(name => live.Place(live.Alice, name, ZoneType.Library)).ToArray();
        loot.ClearSummoningSickness();
        live.AddMana(live.Alice, "{4}{G}{G}");
        var first = Fork(live, 342, decline: true);
        var second = Fork(live, 342, decline: true);
        foreach (var fork in new[] { first, second })
        {
            var player = fork.State.PlayerFor(live.Alice);
            var source = (Permanent)fork.State.CardMap[loot.InstanceId];
            using (fork.Driver.Open())
            {
                var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
                Assert.True(await fork.Driver.ActAsync(player, new PriorityAction.ActivateAbility(ability, [])));
                await fork.Driver.PriorityRoundAsync();
            }
        }
        var ordered = first.State.PlayerFor(live.Alice).Zones.Library.CardsView.Select(c => c.InstanceId).ToArray();

        Assert.Equal(ordered, second.State.PlayerFor(live.Alice).Zones.Library.CardsView.Select(c => c.InstanceId));
        Assert.Equal(cards.Skip(6).Select(c => c.InstanceId), ordered.Take(2));
        Assert.Equal(cards.Take(6).Select(c => c.InstanceId).Order(), ordered.Skip(2).Order());
        Assert.Equal(cards, live.Alice.Zones.Library.CardsView);
        Assert.False(loot.IsTapped);
        Assert.True(live.Services.Stack.IsEmpty);
    }

    private static Task<bool> Play(TestGame game, Player player, ICard land) =>
        game.ActAsync(player, new PriorityAction.PlayLand(land));

    private static SandboxGame Fork(TestGame game, int seed, bool decline = false)
    {
        var fork = SandboxGame.From(game.Players, new GameRandom(seed), _ =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            if (decline) agent.QueueLibraryPick(_ => null);
            return agent;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        return fork;
    }

    private static async Task Activate(TestGame game, Player player, Permanent loot)
    {
        loot.ClearSummoningSickness();
        game.AddMana(player, "{4}{G}{G}");
        Assert.True(await game.ActivateAsync(player, Assert.Single(loot.Abilities.OfType<IActivatedAbility>())));
        Assert.True(loot.IsTapped);
    }
}
