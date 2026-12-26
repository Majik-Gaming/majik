using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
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
[PlaysFamily(LandAnimationAttackCounterFamily.FamilyName)]
public sealed class RagingRavineInAGameTests
{
    private const string Ravine = "Raging Ravine";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == Ravine;

    [Fact]
    [Validates(Ravine, 3)]
    public async Task EachAnimationAddsOneAttackTriggerThroughCleanup()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var land = (Permanent)game.Place(game.Alice, Ravine);
        land.ClearSummoningSickness();
        await Animate(game, game.Alice, land, "2RG");
        await Animate(game, game.Alice, land, "2RG");
        AssertRavineForm(game, land, 3);
        await Attack(game, game.Alice, game.Bob, land, 2);
        AssertLand(game, land);
        Assert.Equal(2, Counters(land));

        await Animate(game, game.Alice, land, "2RG");
        AssertRavineForm(game, land, 5);
        await Attack(game, game.Alice, game.Bob, land, 1);
        AssertLand(game, land);
        Assert.Equal(3, Counters(land));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheStockLandEntersTappedAndItsTwoColorsAndAnimationObeyCreatureTiming(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Ravine], EmbeddedCardRepository.Shared, seats));
        var deck = new TestSeat(Deck: [Ravine, .. ScenarioKit.Library]);
        using var game = new TestGame(seats == 2 ? deck : null, carol: seats == 4 ? new() : null,
            dave: seats == 4 ? deck : null, playersGame: true);
        var you = seats == 4 ? game.Players[^1] : game.Alice;
        game.SetTurn(you);
        var land = (Permanent)you.Zones.Library.CardsView.Single(card => card.Name == Ravine);
        game.Services.Zones.MoveCard(land, ZoneType.Library, ZoneType.Hand);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(land)));
        Assert.True(land.IsTapped);
        Assert.Empty(land.ManaCost);
        Assert.Empty(land.Subtypes);
        Assert.Empty(land.Supertypes);
        AssertLand(game, land);

        var modes = land.Abilities.OfType<ManaAbility>().ToArray();
        Assert.Equal(new[] { "G", "R" }, modes.Select(mode => mode.ManaGenerated.ToString()).Order());
        foreach (var mode in modes)
        {
            land.Untap();
            Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, mode)));
            Assert.True(land.IsTapped);
            Assert.Equal(ManaCounts.Of(mode.ManaGenerated), you.ManaPool.Counts);
            you.EmptyManaPool();
        }
        land.Untap();
        await Animate(game, you, land, "2RG");
        AssertRavineForm(game, land, 3);
        Assert.DoesNotContain(land, CombatDeclarationRules.EligibleAttackers(you, game.Players, game.Services.Effects));
        await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, modes[0]));
        Assert.False(land.IsTapped);
        Assert.Equal(0, you.ManaPool.Total);
        game.Services.Effects.Register(AbilityEffects.Gains(land, GrantedAbility.Keyword("Haste")));
        Assert.Contains(land, CombatDeclarationRules.EligibleAttackers(you, game.Players, game.Services.Effects));
        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(land, modes[0])));
        Assert.True(land.IsTapped);
    }

    [Fact]
    public async Task AnOpponentsAnimationAfterCleanupCarriesNoRavineTrigger()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var land = (Permanent)game.Place(game.Alice, Ravine);
        land.ClearSummoningSickness();
        await Animate(game, game.Alice, land, "2RG");
        await Attack(game, game.Alice, game.Bob, land, 1);
        var spellbomb = (Permanent)game.Place(game.Bob, "Lifespark Spellbomb");
        var animateOther = Assert.Single(spellbomb.Abilities.OfType<ActivatedAbility>(),
            ability => ability.TargetRequests.Count != 0);
        game.AddMana(game.Bob, "G");
        Assert.True(await game.ActivateAsync(game.Bob, animateOther, land));
        await game.ResolveAsync();
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.Empty(land.Abilities.OfType<TriggeredAbility>());

        await Attack(game, game.Alice, game.Bob, land, 0);
        Assert.Equal(1, Counters(land));
    }

    [Fact]
    public async Task TheGrantFollowsControlAndAnIndependentCopyGetsOneOnlyWhenItAnimates()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library), carol: new());
        var land = (Permanent)game.Place(game.Alice, Ravine);
        await Animate(game, game.Alice, land, "2RG");
        var copy = Assert.Single(TokenFactory.CreateCopies(land, game.Carol, zones: game.Services.Zones));
        AssertLand(game, copy);
        await Animate(game, game.Carol, copy, "2RG");
        Assert.Single(copy.Abilities.OfType<TriggeredAbility>());
        Assert.Single(land.Abilities.OfType<TriggeredAbility>());

        game.Services.Effects.Register(ControlEffects.Gain(land, game.Bob));
        land.ClearSummoningSickness();
        await Attack(game, game.Bob, game.Carol, land, 1);
        Assert.Equal(1, Counters(land));
        Assert.Equal(0, Counters(copy));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OldAbilitiesCannotAnimateOrCounterTheReturnedLand(bool afterAttacking)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var land = (Permanent)game.Place(game.Alice, Ravine);
        var original = land.Ref;
        void Blink()
        {
            game.Leave(land, ZoneType.Exile);
            game.Services.Zones.MoveCard(land, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }

        if (afterAttacking)
        {
            land.ClearSummoningSickness();
            await Animate(game, game.Alice, land, "2RG");
            await Attack(game, game.Alice, game.Bob, land, 1, Blink);
        }
        else
        {
            game.AddMana(game.Alice, "2RG");
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(land.Abilities.OfType<ActivatedAbility>())));
            Blink();
            await game.ResolveAsync();
        }
        Assert.NotEqual(original, land.Ref);
        AssertLand(game, land);
        Assert.Equal(0, Counters(land));
    }

    [Fact]
    public async Task PendingFiringsResolveInTheOriginalAndItsForkAfterTheGrantIsRemoved()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var land = (Permanent)game.Place(game.Alice, Ravine);
        land.ClearSummoningSickness();
        await Animate(game, game.Alice, land, "2RG");
        await Animate(game, game.Alice, land, "2RG");
        SandboxGame? saved = null;
        await Attack(game, game.Alice, game.Bob, land, 2, () =>
        {
            game.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(land));
            Assert.Empty(land.Abilities.OfType<TriggeredAbility>());
            saved = SandboxGame.From(game.Players, new GameRandom(15), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        });
        Assert.Equal(2, Counters(land));

        var fork = Assert.IsType<SandboxGame>(saved);
        Assert.True(fork.State.IsComplete);
        var forkLand = Assert.IsAssignableFrom<Permanent>(fork.Game.Players[0].Zones.Battlefield.CardsView.Single());
        Assert.Equal(land.Ref, forkLand.Ref);
        Assert.Empty(forkLand.Abilities.OfType<TriggeredAbility>());
        Assert.Equal(0, Counters(forkLand));
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(2, Counters(forkLand));
    }

    [Theory]
    [InlineData("Den of the Bugbear", "3R")]
    [InlineData("Hive of the Eye Tyrant", "3B")]
    public async Task LegacyQuotedAttackGrantsAlsoExpire(string name, string cost)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var land = (Permanent)game.Place(game.Alice, name);
        Assert.Empty(land.Abilities.OfType<TriggeredAbility>());
        await Animate(game, game.Alice, land, cost);
        await Animate(game, game.Alice, land, cost);
        Assert.Equal(2, land.Abilities.OfType<TriggeredAbility>().Count());
        land.ClearSummoningSickness();
        if (name == "Hive of the Eye Tyrant")
        {
            var first = game.Place(game.Bob, "Forest", ZoneType.Graveyard);
            var second = game.Place(game.Bob, "Island", ZoneType.Graveyard);
            game.Script(game.Alice).QueueTargets([first]);
            game.Script(game.Alice).QueueTargets([second]);
            await Attack(game, game.Alice, game.Bob, land, 2);
            Assert.Equal(ZoneType.Exile, first.Zone);
            Assert.Equal(ZoneType.Exile, second.Zone);
        }
        else
        {
            await Attack(game, game.Alice, game.Bob, land, 2);
            Assert.Equal(2, game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
        }

        AssertLand(game, land);
        TypeEffects.RegisterLandAnimation(game.Services.Effects, land, null, 3, 3, grantsHaste: false, expiresAtEndOfTurn: true);
        land.ClearSummoningSickness();
        await Attack(game, game.Alice, game.Bob, land, 0);
    }

    [Theory]
    [InlineData("put two +1/+1 counters on it")]
    [InlineData("you may put a +1/+1 counter on it")]
    [InlineData("put a +1/+1 counter on target creature")]
    public void TheDefinitionReaderRefusesDifferentQuotes(string instruction)
    {
        var row = new CardEntity
        {
            Name = "Animation fixture", TypeLine = "Land", Layout = "normal",
            OracleText = "{2}{R}{G}: Until end of turn, this land becomes a 3/3 red and green "
                + $"Elemental creature with \"Whenever this creature attacks, {instruction}.\" It's still a land.",
        };
        var occurrence = Assert.Single(PrintedLines.Of(row), line => line.Number == 1);
        Assert.Null(new LandAnimationAttackCounterFamily().Read(row, occurrence));
    }

    private static async Task Animate(TestGame game, Player controller, Permanent land, string cost)
    {
        var activation = Assert.Single(land.Abilities.OfType<ActivatedAbility>());
        game.AddMana(controller, cost);
        Assert.True(await game.ActivateAsync(controller, activation));
        await game.ResolveAsync();
    }

    private static async Task Attack(TestGame game, Player you, Player defender, Permanent land, int expected,
        Action? respond = null)
    {
        var before = Counters(land);
        var objectAtAttack = land.Ref;
        var firings = -1;
        game.Script(you).QueueAttackers(new CombatPlan([new(land, defender)]));
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var queued = game.Services.Stack.GetAll().OfType<TriggeredAbility>()
                .Where(firing => ReferenceEquals(firing.Source, land)).ToArray();
            firings = queued.Length;
            Assert.Equal(before, Counters(land));
            Assert.All(queued, firing =>
            {
                Assert.Same(you, firing.Controller);
                Assert.Equal(objectAtAttack, firing.SourceObject);
            });
            respond?.Invoke();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.Equal(expected, firings);
    }

    private static int Counters(Permanent land) => land.Counters.Count(CounterType.PlusOnePlusOne);

    private static void AssertRavineForm(TestGame game, Permanent land, int power)
    {
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.True(CurrentCharacteristics.HasSubtype(land, CardSubtype.Elemental));
        Assert.Equal(new[] { ManaColor.Red, ManaColor.Green }, game.Services.Effects.EffectiveColors(land).Order());
        Assert.Equal((power, power), (land.GetEffectivePower(), land.GetEffectiveToughness()));
    }

    private static void AssertLand(TestGame game, Permanent land)
    {
        Assert.True(CurrentCharacteristics.HasType(land, CardType.Land));
        Assert.False(CurrentCharacteristics.HasType(land, CardType.Creature));
        Assert.Empty(game.Services.Effects.EffectiveColors(land));
        Assert.Empty(land.Abilities.OfType<TriggeredAbility>());
    }
}
