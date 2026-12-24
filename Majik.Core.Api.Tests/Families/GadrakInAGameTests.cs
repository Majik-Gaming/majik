using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(EndStepNontokenDeathTreasureFamily.FamilyName)]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class GadrakInAGameTests
{
    internal const string Gadrak = "Gadrak, the Crown-Scourge";

    public static bool Selects(CardEntity card) => card.Name == Gadrak;

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    [Fact]
    [Validates(Gadrak, 1)]
    [Validates(Gadrak, 2)]
    public async Task FourArtifactsAllowTheDeclarationAndLosingOneDoesNotEndTheAttack()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.Place(game.Alice, "Ornithopter");
        game.Place(game.Alice, "Memnite");
        game.Place(game.Alice, "Welding Jar");
        game.Place(game.Bob, "Welding Jar");
        game.Place(game.Alice, "Forest");
        var dragon = (Permanent)game.Place(game.Alice, Gadrak, ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2R");
        Assert.True(await game.CastAsync(game.Alice, dragon));
        await game.ResolveAsync();
        Assert.True(dragon.HasEffectiveKeyword("Flying"));
        dragon.ClearSummoningSickness();
        Assert.False(ConditionalCombatRestrictionInAGameTests.CanAttack(game, dragon));

        var fourth = game.Place(game.Alice, "Darksteel Citadel");
        Assert.True(ConditionalCombatRestrictionInAGameTests.CanAttack(game, dragon));

        var sawDeclaration = false;
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            sawDeclaration = true;
            Move(game, fourth, ZoneType.Exile);
            Assert.True(CombatStatus.Of(game.Alice)!.IsAttacking(dragon));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);

        Assert.True(sawDeclaration);
        Assert.Equal(15, game.Bob.LifeTotal);
    }

    [Fact]
    [Validates(Gadrak, 3)]
    public async Task TheEndStepCountsDeathsBeforeEntryAndInResponseForItsOriginalController()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Carol);
        var earlier = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var token = TokenFactory.CreateCopies(earlier, game.Alice, 1, game.Services.Zones).Single();
        var island = game.Place(game.Carol, "Island");
        game.Services.Zones.MoveCardsTo(
        [
            new ZoneMove(earlier, ZoneType.Graveyard),
            new ZoneMove(token, ZoneType.Graveyard),
            new ZoneMove(island, ZoneType.Graveyard),
        ]);
        Assert.Equal(2, game.Services.TurnState.CreaturesDiedThisTurn);

        var dragon = (Permanent)game.Place(game.Carol, Gadrak);
        var later = game.Place(game.Alice, "Hill Giant");
        var exile = game.Place(game.Carol, "Grizzly Bears");
        var waiting = game.Record<TriggeredAbilityTriggeredEvent>();
        SandboxGame? fork = null;
        game.Script(game.Carol).QueuePriorityAt(StepStateType.End, _ =>
        {
            var firing = Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>());
            Assert.Same(dragon, firing.Source);
            Assert.Same(game.Carol, firing.Controller);
            Move(game, later, ZoneType.Graveyard);
            Move(game, exile, ZoneType.Exile);
            game.Services.Effects.Register(ControlEffects.Gain(dragon, game.Alice));
            fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: game.Services.Stack, liveTurnState: game.Services.TurnState, cardRepo: EmbeddedCardRepository.Shared);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.End);

        Assert.Single(waiting);
        Assert.Equal(2, Treasures(game.Carol));
        Assert.Equal(0, Treasures(game.Alice));
        Assert.Equal(0, Treasures(game.Bob));
        Assert.NotNull(fork);
        Assert.Empty(fork.State.StackCopyIssues);
        Assert.Equal(2, fork.Game.Services.TurnState.NontokenCreaturesDiedThisTurn);
        using (fork.Driver.Open())
        {
            await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(2, Treasures(fork.State.PlayerFor(game.Carol)));
        Assert.Equal(2, Treasures(game.Carol));
    }

    [Fact]
    public async Task AnOpponentsEndStepDoesNotTriggerAndTheNextTurnResetsTheCount()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        using var scope = game.Game.EnterScope();
        var dragon = (Permanent)game.Place(game.Alice, Gadrak);
        var waiting = game.Record<TriggeredAbilityTriggeredEvent>();
        game.SetTurn(game.Bob);
        Move(game, game.Place(game.Bob, "Hill Giant"), ZoneType.Graveyard);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(waiting);

        await game.RunTurnAsync(game.Alice);

        Assert.Same(dragon, Assert.Single(waiting).Ability.Source);
        Assert.Equal(0, Treasures(game.Alice));
    }

    [Fact]
    public async Task ADeathRedirectedToExileDoesNotCreateTreasure()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Gadrak);
        await game.EnterAsync(game.Bob, "Rest in Peace");
        await game.ResolveAsync();
        var bear = game.Place(game.Bob, "Grizzly Bears");
        using (game.Game.EnterScope()) Move(game, bear, ZoneType.Graveyard);

        Assert.Equal(ZoneType.Exile, bear.Zone);
        await game.BeginStepAsync(StepStateType.End);

        Assert.Equal(0, Treasures(game.Alice));
    }

    [Theory]
    [InlineData("your end step", "each end step")]
    [InlineData("nontoken creature", "creature")]
    [InlineData("nontoken creature", "nontoken permanent")]
    [InlineData("Treasure Token", "Gold Token")]
    [InlineData("died this turn", "died this combat")]
    public void TheReaderRejectsDifferentInstructions(string from, string to)
    {
        var family = new EndStepNontokenDeathTreasureFamily();
        var original = Assert.Single(family.LinesOf(Gadrak)).Reading;
        var changed = family.TryRender(original)!.Replace(from, to, StringComparison.Ordinal);
        var fixture = new CardEntity { Name = "Fixture dragon", TypeLine = "Creature — Dragon", OracleText = changed };
        Assert.Null(family.Read(fixture, changed));
    }

    private static void Move(TestGame game, ICard card, ZoneType to) =>
        game.Services.Zones.MoveCard(card, card.Zone, to);

    private static int Treasures(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken && card.Name == "Treasure Token");
}
