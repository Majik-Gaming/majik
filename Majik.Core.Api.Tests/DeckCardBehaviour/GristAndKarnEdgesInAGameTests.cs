using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>Grist, the Hunger Tide and Karn, the Great Creator beside copies, replacements, a change of control and a
/// copied game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[WholeCards.OwnCardRows("Karn animates artifacts with different mana values, including an X off the stack and a card with no mana cost.")]
public sealed class GristAndKarnEdgesInAGameTests
{
    private const string Grist = GristLoyaltyInAGameTests.Grist;
    private const string Karn = KarnLoyaltyInAGameTests.Karn;

    private static TestGame Game(int seats, params string[] deck) =>
        new(new(Deck: deck), new(Deck: deck), seats == 4 ? new(Deck: deck) : null, dave: seats == 4 ? new(Deck: deck) : null);

    private static async Task Activate(TestGame game, Player player, Permanent walker, int change)
    {
        var ability = walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == change);
        (await game.ActAsync(player, new PriorityAction.ActivateLoyaltyAbility(ability, []))).Should().BeTrue();
        await game.ResolveAsync();
    }

    /// <summary>CR 604.3, 707.10f: a creature on the stack, a planeswalker and nothing else once it is there.</summary>
    [Fact]
    public async Task ACopyOfTheGristSpell_IsAPlaneswalkerWithItsLoyalty()
    {
        using var game = Game(2);
        var grist = game.Place(game.Alice, Grist, ZoneType.Hand);
        game.AddMana(game.Alice, "1BG");
        game.SetTurn(game.Alice);
        (await game.CastAsync(game.Alice, grist)).Should().BeTrue();
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!);
        ((Majik.Core.Spells.Spell)game.Services.Stack.Top!).IsCopy.Should().BeTrue();
        await game.ResolveAsync();

        // The legend rule leaves one of the two (CR 704.5j).
        var kept = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Should().ContainSingle(c => c.Name == Grist).Which;
        kept.IsEffectivelyCreature().Should().BeFalse();
        kept.HasSubtype(CardSubtype.Insect).Should().BeFalse();
        kept.GetEffectiveLoyalty().Should().Be(3);
        kept.EffectiveAbilities.OfType<LoyaltyAbility>().Should().HaveCount(3);
    }

    /// <summary>CR 400.7, 707.2: off the battlefield the copying card is itself again, not Grist's Insect.</summary>
    [Fact]
    public async Task ACardThatWasACopyOfGrist_IsNoInsectInTheGraveyard()
    {
        using var game = Game(4);
        var grist = game.Place(game.Bob, Grist);
        var impersonator = (Permanent)game.Place(game.Alice, "Clever Impersonator", ZoneType.Hand);
        game.AddMana(game.Alice, "2UU");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueFromPile(grist);
        (await game.CastAsync(game.Alice, impersonator)).Should().BeTrue();
        await game.ResolveAsync();
        impersonator.GetEffectiveName().Should().Be(Grist);
        impersonator.IsEffectivelyCreature().Should().BeFalse();
        impersonator.GetEffectiveLoyalty().Should().Be(3);
        game.Place(game.Alice, "Universal Automaton", ZoneType.Library);
        await Activate(game, game.Alice, impersonator, 1);
        impersonator.GetEffectiveLoyalty().Should().Be(5);

        game.Leave(impersonator, ZoneType.Graveyard);
        impersonator.HasSubtype(CardSubtype.Insect).Should().BeFalse();
        impersonator.HasSubtype(CardSubtype.Shapeshifter).Should().BeTrue();
        game.Leave(grist, ZoneType.Graveyard);
        grist.HasSubtype(CardSubtype.Insect).Should().BeTrue();
        grist.HasType(CardType.Creature).Should().BeTrue();
    }

    /// <summary>CR 614.6, 701.17c: a card milled into exile is still a milled card.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UnderRestInPeace_GristStillFindsTheInsects(int seats)
    {
        using var game = Game(seats);
        game.Place(game.Bob, "Rest in Peace");
        var grist = (Permanent)await game.EnterAsync(game.Alice, Grist);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Universal Automaton", ZoneType.Library);
        game.SetTurn(game.Alice);
        await Activate(game, game.Alice, grist, 1);

        game.Alice.Zones.Exile.CardsView.Should().HaveCount(3);
        grist.GetEffectiveLoyalty().Should().Be(7);
        game.Alice.Zones.Battlefield.CardsView.Count(c => c is Permanent { IsToken: true }).Should().Be(4);
        // An emptied library loses nothing before a draw (CR 704.5b).
        game.Alice.HasLost.Should().BeFalse();
    }

    /// <summary>CR 604.3, 704.5i: the last loyalty puts Grist into the graveyard as a creature card before the count.</summary>
    [Fact]
    public async Task ForItsLastFiveLoyalty_GristCountsItself()
    {
        using var game = Game(4);
        var grist = (Permanent)await game.EnterAsync(game.Alice, Grist);
        grist.Counters.Add(CounterType.Loyalty, 2);
        game.SetTurn(game.Alice);
        await Activate(game, game.Alice, grist, -5);

        grist.Zone.Should().Be(ZoneType.Graveyard);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 19, 19, 19);
    }

    /// <summary>CR 202.3b, 202.3e, 704.5f: no mana cost, or an X off the stack, is a size of zero.</summary>
    [Theory]
    [InlineData("Darksteel Citadel", null)]
    [InlineData("Chalice of the Void", null)]
    [InlineData("Smuggler's Copter", 2)]
    [InlineData("The One Ring", 4)]
    public async Task KarnSizesAnArtifactByItsManaValue(string name, int? size)
    {
        using var game = Game(2);
        var karn = (Permanent)await game.EnterAsync(game.Alice, Karn);
        var artifact = (Permanent)game.Place(game.Alice, name);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([artifact]);
        await Activate(game, game.Alice, karn, 1);

        artifact.Zone.Should().Be(size is null ? ZoneType.Graveyard : ZoneType.Battlefield);
        if (size is null) return;
        (artifact.IsEffectivelyCreature(), artifact.GetEffectivePower(), artifact.GetEffectiveToughness()).Should().Be((true, size.Value, size.Value));
    }

    /// <summary>CR 611.2a: "your next turn" is the turn of the player who activated it, whoever controls Karn by then.</summary>
    [Fact]
    public async Task AStolenKarnsAnimation_LastsUntilTheThiefsNextTurn()
    {
        using var game = Game(4, "Forest", "Forest", "Forest", "Forest", "Forest");
        var karn = (Permanent)await game.EnterAsync(game.Bob, Karn);
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(karn, game.Alice));
        var stone = (Permanent)game.Place(game.Carol, "Mind Stone");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([stone]);
        await Activate(game, game.Alice, karn, 1);

        var animated = new List<bool>();
        game.Services.EventBus.Subscribe<TurnStartedEvent>(_ => animated.Add(stone.IsEffectivelyCreature()));
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 5);
        karn.Controller.Should().BeSameAs(game.Bob);
        animated.Should().Equal(true, true, true, false);
    }

    /// <summary>An activated or triggered ability with the same instruction, copied with the game while it is on the
    /// stack: each game asks its own player and changes only its own cards (CR 603.12).</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ACopiedGameAnswersTheSacrificeOrTheWishForItself(bool activated, bool sacrifice)
    {
        var effect = ((LoyaltyAbilityDef)NamedCardFactory.RequireDefinition(sacrifice ? Grist : Karn).Faces[0].Abilities
            .Single(a => a is LoyaltyAbilityDef { Change: -2 })).Effect;
        var builder = CardDefinition.Artifact("Mind Stone", "{2}");
        builder = activated
            ? builder.WithAbility(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default, effect, TimingDef.AnyTime))
            : builder.WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), effect));
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { ["Mind Stone"] = builder.Build() });
        var bears = game.Place(game.Alice, "Grizzly Bears");
        var giant = game.Place(game.Bob, "Hill Giant");
        var ring = game.Place(game.Alice, "Sol Ring", ZoneType.Exile);
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone", activated ? ZoneType.Battlefield : ZoneType.Hand);
        game.SetTurn(game.Alice);

        SandboxGame? fork = null;
        var copied = new ScriptedAgent { PlainAnswers = true };
        void Fork() => fork = SandboxGame.From(game.Players, new GameRandom(3),
            seat => seat.Id == game.Alice.Id ? copied : new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        if (activated)
        {
            (await game.ActivateAsync(game.Alice, stone.EffectiveAbilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
            Fork();
        }
        else
        {
            game.AddMana(game.Alice, "2");
            (await game.CastAsync(game.Alice, stone)).Should().BeTrue();
            for (var i = 0; i < 4; i++)
                game.Script(game.Bob).QueuePriorityAt(StateMachine.StepStateType.PreCombatMain, _ =>
                {
                    if (fork is null && game.Services.Stack.Top is TriggeredAbility) Fork();
                    return PriorityAction.Pass;
                });
        }

        // The real game declines, the copy accepts.
        Answer(game.Script(game.Alice), accept: false, giant, ring);
        await game.ResolveAsync();
        fork.Should().NotBeNull();
        fork!.State.Stack!.CopyIssues.Should().BeEmpty();
        ICard InCopy(ICard card) => fork.State.CardMap[card.InstanceId];
        Answer(copied, accept: true, InCopy(giant), InCopy(ring));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        if (sacrifice)
            (InCopy(bears).Zone, InCopy(giant).Zone).Should().Be((ZoneType.Graveyard, ZoneType.Graveyard));
        else InCopy(ring).Zone.Should().Be(ZoneType.Hand);
        (bears.Zone, giant.Zone, ring.Zone).Should().Be((ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Exile));

        void Answer(ScriptedAgent agent, bool accept, ICard victim, ICard wished)
        {
            if (!sacrifice)
            {
                agent.QueueFromPile(accept ? wished : null);
                return;
            }
            agent.QueueYesNo(accept);
            agent.OtherTargets = request => [request.LegalCandidates.Single(c => ReferenceEquals(c, victim))];
        }
    }
}
