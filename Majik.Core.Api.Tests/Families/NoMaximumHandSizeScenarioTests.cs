using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6521 — what the cleanup step does with a definition-built "You have no maximum hand size." in the cases the family's
/// scenarios do not reach: several sources, a source that goes before the step, a permanent with no abilities (face-down,
/// or one that lost them), a copy that outlives its original, an owner who leaves, a fork. Each game is whole turns, and
/// a seat holds nine cards at its cleanup step.
/// </summary>
public sealed class NoMaximumHandSizeScenarioTests
{
    private const string Vessel = "Thought Vessel";
    private const string Tower = "Reliquary Tower";

    private static readonly Cleanup Keeps = new(Discarded: 0, Kept: 9);
    private static readonly Cleanup Discards = new(Discarded: 2, Kept: 7);

    private static TestGame NewGame(int seats = 2) =>
        new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
            seats > 2 ? new TestSeat(Deck: ScenarioKit.Library) : null);

    // CR 402.2 — each permanent is a reason of its own: one gone leaves the limit lifted, both gone restore the seven.
    [Fact]
    public async Task TwoSources_OneLeaves_TheLimitStaysLifted()
    {
        using var game = NewGame();
        var first = game.Place(game.Alice, Vessel);
        game.Place(game.Alice, Tower);
        ScenarioKit.Leave(game, first);

        (await NoMaximumHandSizeGames.CleanupOf(game, game.Alice, 2)).Should().Be(Keeps);
    }

    [Fact]
    public async Task TwoSources_BothLeave_TheLimitIsSeven()
    {
        using var game = NewGame();
        ScenarioKit.Leave(game, game.Place(game.Alice, Vessel));
        ScenarioKit.Leave(game, game.Place(game.Alice, Tower));

        (await NoMaximumHandSizeGames.CleanupOf(game, game.Alice, 2)).Should().Be(Discards);
    }

    // CR 514.1, 400.7 — the rule is read when the step discards: a source gone in the end step gives nothing.
    [Fact]
    public async Task ASourceThatLeavesInTheEndStep_GivesNothingAtTheCleanupStep()
    {
        using var game = NewGame();
        var source = game.Place(game.Alice, Vessel);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            ScenarioKit.Leave(game, source);
            return PriorityAction.Pass;
        });

        (await NoMaximumHandSizeGames.CleanupOf(game, game.Alice, 2)).Should().Be(Discards);
        source.Zone.Should().Be(Zones.ZoneType.Graveyard);
    }

    // CR 708.2 — a face-down permanent has no abilities, so it gives nothing; turned face up it gives the limit back.
    [Fact]
    public async Task AFaceDownSource_GivesNothing()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, Vessel);
        using (game.Game.EnterScope()) source.MarkFaceDown();

        (await NoMaximumHandSizeGames.CleanupOf(game, game.Alice, 2)).Should().Be(Discards);
    }

    [Fact]
    public async Task ASourceTurnedFaceUp_GivesItAgain()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, Vessel);
        using (game.Game.EnterScope())
        {
            source.MarkFaceDown();
            source.TurnFaceUp();
        }

        (await NoMaximumHandSizeGames.CleanupOf(game, game.Alice, 2)).Should().Be(Keeps);
    }

    // CR 613.1f — a source that lost all its abilities gives nothing, while it has lost them (here to a permanent that stays
    // through the turn: Dress Down is sacrificed in the end step).
    [Fact]
    public async Task ASourceThatLostAllItsAbilities_GivesNothing()
    {
        using var game = NewGame();
        game.Place(game.Alice, Vessel);
        var remover = (Permanent)game.Place(game.Bob, "Memnite");
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), new LayerPart.Abilities(AbilityChange.RemoveAll)),
            Layer.Abilities, remover));

        (await NoMaximumHandSizeGames.CleanupOf(game, game.Alice, 2)).Should().Be(Discards);
    }

    [Fact]
    public async Task ASourceWhoseAbilityLossEnded_GivesItAgain()
    {
        using var game = NewGame();
        game.Place(game.Alice, Vessel);
        var remover = (Permanent)game.Place(game.Bob, "Memnite");
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), new LayerPart.Abilities(AbilityChange.RemoveAll)),
            Layer.Abilities, remover));
        ScenarioKit.Leave(game, remover);

        (await NoMaximumHandSizeGames.CleanupOf(game, game.Alice, 2)).Should().Be(Keeps);
    }

    // CR 707.2 — a token copy has the copiable ability, and stays when the original is gone.
    [Fact]
    public async Task ATokenCopy_KeepsTheLimitLifted_WhenTheOriginalIsGone()
    {
        using var game = NewGame();
        var original = (Permanent)game.Place(game.Bob, Vessel);
        using (game.Game.EnterScope()) TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones);
        ScenarioKit.Leave(game, original);

        (await NoMaximumHandSizeGames.CleanupOf(game, game.Alice, 2)).Should().Be(Keeps);
    }

    // CR 707.2, 109.5 — a permanent that becomes a copy has the ability for its own controller, whether the copied card is built
    // from a definition or by the binder (Spellbook), and the copied permanent's controller is the other seat.
    [Theory]
    [InlineData(Vessel)]
    [InlineData("Spellbook")]
    public async Task APermanentThatBecomesACopy_LiftsItsOwnControllersLimit(string copied)
    {
        using var game = NewGame();
        var original = (Permanent)game.Place(game.Bob, copied);
        var copy = (Permanent)game.Place(game.Alice, "Memnite");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        ScenarioKit.Leave(game, original);

        (await NoMaximumHandSizeGames.CleanupOf(game, game.Alice, 2)).Should().Be(Keeps);
        (await NoMaximumHandSizeGames.CleanupOf(game, game.Bob, 3)).Should().Be(Discards);
    }

    // CR 402.2 — the binder's text match adds nothing to a card whose definition has the line, so each printed line is one ability.
    [Theory]
    [InlineData(Tower)]
    [InlineData(Vessel)]
    [InlineData("Decanter of Endless Water")]
    [InlineData("Spellbook")]
    [InlineData("Graceful Adept")]
    public void OnePrintedLine_IsOneAbility_HoweverTheCardIsBuilt(string name)
    {
        using var game = NewGame();

        game.Place(game.Alice, name).Abilities.OfType<NoMaximumHandSizeAbility>().Should().ContainSingle();
    }

    // CR 800.4a — the objects a player owns leave the game with them: the seat that had taken their source is limited again.
    [Fact]
    public async Task AnOwnerWhoLeaves_TakesTheSourceFromItsController()
    {
        using var game = NewGame(seats: 3);
        var source = (Permanent)game.Place(game.Alice, Vessel);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        MaximumHandSize.For(game.Bob, game.Players).Should().BeNull();

        var leaving = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await leaving;

        game.Alice.HasLost.Should().BeTrue();
        (await NoMaximumHandSizeGames.CleanupOf(game, game.Bob, 3)).Should().Be(Discards);
    }

    // CR 402.2 — the one-shot "for the rest of the game" and a source are two reasons: either lifts the limit.
    [Fact]
    public async Task TheRestOfTheGameFlag_AndASource_AreIndependent()
    {
        using var game = NewGame();
        game.Alice.RemoveMaximumHandSizeForRestOfGame();
        var source = game.Place(game.Alice, Vessel);
        ScenarioKit.Leave(game, source);

        (await NoMaximumHandSizeGames.CleanupOf(game, game.Alice, 2)).Should().Be(Keeps);
    }

    // A fork judges the limit on its own copy of the permanent, and the live game's stays.
    [Fact]
    public void AFork_HoldsTheSameLimit_ThroughItsOwnPermanent()
    {
        using var game = NewGame();
        game.Place(game.Alice, Vessel);
        game.Alice.RemoveMaximumHandSizeForRestOfGame();

        var copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, CardData.EmbeddedCardRepository.Shared);
        var seat = copy.State.PlayerFor(game.Alice);
        var vessel = (Permanent)seat.Zones.Battlefield.GetCards().Single();
        vessel.Should().NotBeSameAs(game.Alice.Zones.Battlefield.GetCards().Single());

        MaximumHandSize.For(seat, copy.State.Players).Should().BeNull();
        using var scope = game.Game.EnterScope();
        MaximumHandSize.For(game.Bob, game.Players).Should().Be(7);
    }

    [Fact]
    public void AForkWithOnlyTheSource_HoldsTheLimitWithoutTheFlag()
    {
        using var game = NewGame();
        game.Place(game.Alice, Vessel);

        var copy = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, CardData.EmbeddedCardRepository.Shared);

        copy.State.PlayerFor(game.Alice).HasNoMaximumHandSizeForRestOfGame.Should().BeFalse();
        MaximumHandSize.For(copy.State.PlayerFor(game.Alice), copy.State.Players).Should().BeNull("the forked Vessel carries the frame");
        MaximumHandSize.For(copy.State.PlayerFor(game.Bob), copy.State.Players).Should().Be(7);
    }
}
