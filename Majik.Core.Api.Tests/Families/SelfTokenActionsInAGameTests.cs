using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(SelfTokenActionsFamily.FamilyName)]
public sealed class SelfTokenActionsInAGameTests
{
    private const string Chariot = "Esika's Chariot";
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(Majik.Core.CardData.CardEntity card) => card.Name == Chariot;

    [Fact]
    public async Task TheTwoCatsAreOneCreationAndEnterTogether()
    {
        using var game = new TestGame(carol: new());
        var counts = new List<int>();
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Alice,
            (intent, _) => { counts.Add(intent.Count); return intent; }));
        var visibleAtNotice = new List<int>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true })
                visibleAtNotice.Add(Cats(game.Alice).Length);
        });

        await game.EnterAsync(game.Alice, Chariot);
        await game.ResolveAsync();

        counts.Should().Equal(new[] { 2 }, "the token replacement sees one creation instruction");
        visibleAtNotice.Should().Equal(new[] { 2, 2 }, "both Cats are present when either entry is announced");
        Cats(game.Alice).Should().HaveCount(2).And.AllSatisfy(cat =>
        {
            cat.Name.Should().Be("Cat Token");
            cat.PrintedPowerToughness.Should().Be((2, 2));
            CardColors.GetColors(cat).Should().Equal(ManaColor.Green);
        });
    }

    [Fact]
    public async Task AReplacementDoublesTheSameBatchEvenAfterTheSourceLeaves()
    {
        using var game = new TestGame(carol: new());
        await game.EnterAsync(game.Bob, "Doubling Season");
        var source = await game.EnterAsync(game.Bob, Chariot);
        game.Leave(source, ZoneType.Graveyard);
        var seen = new List<int>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }) seen.Add(Cats(game.Bob).Length);
        });

        await game.ResolveAsync();

        Cats(game.Bob).Should().HaveCount(4);
        seen.Should().Equal(4, 4, 4, 4);
        Cats(game.Alice).Should().BeEmpty();
    }

    [Theory]
    [InlineData(2, "kept")]
    [InlineData(4, "source leaves")]
    [InlineData(4, "source stolen")]
    [InlineData(3, "target stolen")]
    [InlineData(4, "target leaves")]
    public async Task TheDeclaredAttackCopiesOnlyItsOwnStillLegalTarget(int seats, string response)
    {
        using var game = CommanderGame(seats);
        var player = game.Players[^1];
        game.SetTurn(player);
        var source = (Permanent)await ScenarioKit.Cast(game, player, Chariot, "3G");
        await game.ResolveAsync();
        Cats(player).Should().HaveCount(2);
        source.ClearSummoningSickness();
        source.IsEffectivelyCreature().Should().BeFalse();

        var clue = TokenFactory.CreatePredefined(PredefinedToken.Clue, player).Single();
        var treasure = TokenFactory.CreatePredefined(PredefinedToken.Treasure, player).Single();
        var opponentToken = TokenFactory.CreatePredefined(PredefinedToken.Food, game.Alice).Single();
        treasure.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var script = game.Script(player);
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ => Crew(source));
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Alice)]));
        script.QueueTargets([treasure]);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            OriginalFiring(game, source, player).ChosenTargets.Should().ContainSingle().Which.Should().Equal(treasure);
            treasure.Tap();
            if (response == "source leaves") game.Leave(source, ZoneType.Graveyard);
            if (response == "source stolen") source.ChangeController(game.Alice);
            if (response == "target stolen") treasure.ChangeController(game.Alice);
            if (response == "target leaves") game.Leave(treasure, ZoneType.Exile);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(player);

        var offered = script.TargetRequestsSeen.Should().ContainSingle().Which;
        offered.Description.Should().Be("target token you control");
        offered.LegalCandidates.Should().BeEquivalentTo(Cats(player).Cast<object>().Append(clue).Append(treasure));
        offered.LegalCandidates.Should().NotContain(opponentToken).And.NotContain(source);
        Tokens(player, clue.Name).Should().ContainSingle();
        var copies = Tokens(player, treasure.Name).Where(token => !ReferenceEquals(token, treasure)).ToArray();
        if (response.StartsWith("target ", StringComparison.Ordinal))
            copies.Should().BeEmpty();
        else
        {
            var copy = copies.Should().ContainSingle().Which;
            copy.IsTapped.Should().BeFalse();
            copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
            copy.HasType(CardType.Artifact).Should().BeTrue();
            var mana = copy.Abilities.OfType<IManaAbility>().ToArray();
            mana.Select(ability => ability.ManaGenerated).Should().BeEquivalentTo(
                new[] { ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green }.Select(ManaCost.OneOf));
            mana.Should().OnlyContain(ability => ReferenceEquals(ability.Source, copy) && ReferenceEquals(ability.Controller, player));
        }
    }

    [Fact]
    public async Task TwoAttackingChariotsKeepTheirOwnTargetsThroughAFork()
    {
        using var game = CommanderGame(3);
        var first = (Permanent)game.Place(game.Alice, Chariot);
        var second = TokenFactory.CreateCopies(first, game.Alice,
            except: new CopyExceptions(RemoveSupertypes: [CardSupertype.Legendary])).Single();
        await game.ResolveAsync();
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        game.Place(game.Alice, "Craw Wurm");
        game.Place(game.Alice, "Craw Wurm");
        var food = TokenFactory.CreatePredefined(PredefinedToken.Food, game.Alice).Single();
        var creature = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var bears = TokenFactory.CreateCopies(creature, game.Alice, except: new CopyExceptions(AddKeywords: ["Haste"])).Single();
        var script = game.Script(game.Alice);
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ => Crew(first));
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ => Crew(second));
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(first, game.Bob), new AttackerDeclaration(second, game.Carol)]));
        script.QueueTargets([food]);
        script.QueueTargets([bears]);
        SandboxGame? fork = null;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();
            firings.Select(firing => firing.Source).Should().BeEquivalentTo(new object[] { first, second });
            firings.Select(firing => firing.ChosenTargets.Single().Single()).Should().BeEquivalentTo(new object[] { food, bears });
            fork = SandboxGame.From(game.Players, new GameRandom(4991), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, Majik.Core.CardData.EmbeddedCardRepository.Shared);
            fork.State.IsComplete.Should().BeTrue();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);
        fork.Should().NotBeNull();
        var forkedAlice = fork!.State.PlayerFor(game.Alice);
        Tokens(forkedAlice, food.Name).Should().ContainSingle();
        Tokens(forkedAlice, bears.Name).Should().ContainSingle();
        var liveTokens = (Tokens(game.Alice, food.Name).Length, Tokens(game.Alice, bears.Name).Length);
        liveTokens.Should().Be((2, 2));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Tokens(forkedAlice, food.Name).Should().HaveCount(2);
        Tokens(forkedAlice, bears.Name).Should().HaveCount(2).And.OnlyContain(copy => copy.HasEffectiveKeyword("Haste"));
        (Tokens(game.Alice, food.Name).Length, Tokens(game.Alice, bears.Name).Length).Should().Be(liveTokens);
    }

    private static TriggeredAbility OriginalFiring(TestGame game, Permanent source, Player player)
    {
        var firing = game.Services.Stack.GetAll().OfType<TriggeredAbility>().Should().ContainSingle().Which;
        firing.Source.Should().BeSameAs(source);
        firing.Controller.Should().BeSameAs(player);
        return firing;
    }

    private static TestGame CommanderGame(int seats)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest"], Commanders: ["Bello, Bard of the Brambles"]);
        return new TestGame(alice: seat, bob: seat, carol: seats >= 3 ? seat : null, dave: seats >= 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
    }

    private static PriorityAction Crew(Permanent vehicle) => new PriorityAction.ActivateAbility(
        vehicle.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Label == "Crew 4"), []);

    private static Permanent[] Cats(Player player) => player.Zones.Battlefield.CardsView
        .OfType<Permanent>().Where(card => card.IsToken && card.HasSubtype(CardSubtype.Cat)).ToArray();

    private static Permanent[] Tokens(Player player, string name) => player.Zones.Battlefield.CardsView
        .OfType<Permanent>().Where(card => card.IsToken && card.GetEffectiveName() == name).ToArray();
}
