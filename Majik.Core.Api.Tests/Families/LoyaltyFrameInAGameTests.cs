using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The loyalty frame (<see cref="LoyaltyAbilityDef"/>) in real games, on a fixture planeswalker whose abilities are
/// read from their printed words: what is paid and when, when it may be activated and by whom, and what survives a
/// copy, a counter and a fork (CR 606, 306.5, 122).
/// </summary>
[Trait("Category", "Guard")]
public sealed class LoyaltyFrameInAGameTests
{
    private const string Walker = "Frame Walker";
    private const string Draw = "+1: Draw a card.";
    private const string Gain = "−2: You gain 3 life.";
    private const string Grow = "−1: Put a +1/+1 counter on target creature.";

    private static CardEntity Host(string line, string type = "Legendary Planeswalker — Walker") =>
        new() { Name = Walker, TypeLine = type, Layout = "normal", OracleText = line };

    private static LoyaltyAbilityDef Read(string line)
    {
        var frame = Grammar.Engine.ReadLine<LoyaltyAbilityDef>(line, Host(line), out _);
        frame.Should().NotBeNull($"\"{line}\" is a loyalty line");
        Grammar.Engine.Start().Render(NodeKind.Ability, frame!).Should().Be(line);
        return frame!;
    }

    private static Permanent Put(TestGame game, Player player, int loyalty, params string[] lines)
    {
        var builder = CardDefinition.Planeswalker(Walker, "{0}", loyalty);
        foreach (var line in lines) builder.WithAbility(Read(line));
        return (Permanent)game.Enter(player, DefinitionBuild.Build(builder.Build(), player));
    }

    private static LoyaltyAbility Ability(Permanent walker, int change) =>
        walker.EffectiveAbilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == change);

    private static Task<bool> Activate(TestGame game, Player player, Permanent walker, int change) =>
        game.ActAsync(player, new PriorityAction.ActivateLoyaltyAbility(Ability(walker, change), []));

    private static int Hand(Player player) => player.Zones.Hand.GetCards().Count();

    private static TestGame Game(int seats = 2) => new(
        new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
        seats > 2 ? new TestSeat(Deck: ScenarioKit.Library) : null);

    [Fact]
    public async Task TheCostIsPaidOnActivation_TheEffectIsDoneOnResolution()
    {
        using var game = Game();
        var walker = Put(game, game.Alice, 3, Draw, Gain);
        game.SetTurn(game.Alice);

        (await Activate(game, game.Alice, walker, +1)).Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(4, "the counter is the cost (CR 606.4)");
        walker.Counters.Count(CounterType.Loyalty).Should().Be(4, "loyalty is loyalty counters (CR 306.5c, 122)");
        Hand(game.Alice).Should().Be(0);
        await game.ResolveAsync();
        Hand(game.Alice).Should().Be(1);
    }

    [Fact]
    public async Task AMinusAbilityNeedsItsCounters_AndResolvesAfterItsWalkerDies()
    {
        using var game = Game();
        var poor = Put(game, game.Alice, 1, Draw, Gain);
        game.SetTurn(game.Alice);
        (await Activate(game, game.Alice, poor, -2)).Should().BeFalse("it has one loyalty counter (CR 606.6)");
        poor.GetEffectiveLoyalty().Should().Be(1);

        using var other = Game();
        var walker = Put(other, other.Alice, 2, Draw, Gain);
        other.SetTurn(other.Alice);
        (await Activate(other, other.Alice, walker, -2)).Should().BeTrue();
        await other.ResolveAsync();
        walker.Zone.Should().Be(ZoneType.Graveyard, "no loyalty left (CR 704.5i)");
        other.Alice.LifeTotal.Should().Be(23, "the ability exists apart from its source (CR 113.7a)");
    }

    [Fact]
    public async Task OncePerTurnPerPermanent_AgainAfterItLeavesAndReturns()
    {
        using var game = Game();
        var walker = Put(game, game.Alice, 5, Draw, Gain);
        game.SetTurn(game.Alice);
        (await Activate(game, game.Alice, walker, +1)).Should().BeTrue();
        await game.ResolveAsync();
        (await Activate(game, game.Alice, walker, -2)).Should().BeFalse("one loyalty ability each turn (CR 606.3)");
        walker.GetEffectiveLoyalty().Should().Be(6);

        ScenarioKit.Leave(game, walker, ZoneType.Hand);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(walker, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        (await Activate(game, game.Alice, walker, -2)).Should().BeTrue("it is a new permanent (CR 400.7)");
    }

    [Theory]
    [InlineData("opponent's turn")]
    [InlineData("combat")]
    [InlineData("stack")]
    public async Task OnlyAtSorcerySpeed(string when)
    {
        using var game = Game();
        var walker = Put(game, game.Alice, 3, Draw);
        game.SetTurn(when == "opponent's turn" ? game.Bob : game.Alice,
            when == "combat" ? StepStateType.BeginningOfCombat : StepStateType.PreCombatMain);
        if (when == "stack") await ScenarioKit.Cast(game, game.Alice, "Lightning Bolt", "R", game.Bob);

        (await Activate(game, game.Alice, walker, +1)).Should().BeFalse("CR 606.3");
        walker.GetEffectiveLoyalty().Should().Be(3);
    }

    [Fact]
    public async Task AfterAControlChange_TheNewControllerUsesIt_ButNotTwiceInATurn()
    {
        using var game = Game(seats: 3);
        var walker = Put(game, game.Bob, 3, Draw);
        game.SetTurn(game.Bob);
        (await Activate(game, game.Bob, walker, +1)).Should().BeTrue();
        await game.ResolveAsync();

        game.Services.Effects.Register(ControlEffects.Gain(walker, game.Alice));
        (await Activate(game, game.Alice, walker, +1)).Should().BeFalse("it is not Alice's turn, and it was used (CR 606.3)");
        await game.RunTurnAsync(game.Carol, turn: 2);
        await game.RunTurnAsync(game.Alice, turn: 3);
        game.SetTurn(game.Alice, turn: 3);
        var before = Hand(game.Alice);
        var carols = Hand(game.Carol);
        (await Activate(game, game.Alice, walker, +1)).Should().BeTrue();
        await game.ResolveAsync();
        Hand(game.Alice).Should().Be(before + 1, "you is the ability's controller (CR 109.5)");
        Hand(game.Carol).Should().Be(carols);
    }

    [Fact]
    public async Task ATokenCopyHasEveryLineAndItsOwnUse()
    {
        using var game = Game();
        var walker = Put(game, game.Alice, 3, Draw, Gain);
        game.SetTurn(game.Alice);
        (await Activate(game, game.Alice, walker, +1)).Should().BeTrue();
        await game.ResolveAsync();

        Permanent copy;
        using (game.Game.EnterScope()) copy = TokenFactory.CreateCopies(walker, game.Alice, 1, game.Services.Zones).Single();
        // The legend rule would take one (CR 704.5j) at the next check: activate before it.
        copy.EffectiveAbilities.OfType<LoyaltyAbility>().Select(a => a.LoyaltyChange).Should().Equal(1, -2);
        copy.LoyaltyAbilityActivatedThisTurn.Should().BeFalse("its own use (CR 707.2)");
        Ability(copy, -2).Source.Should().BeSameAs(copy);
    }

    [Fact]
    public async Task CounteringTheAbilityDoesNotRefundTheLoyalty()
    {
        using var game = Game();
        var walker = Put(game, game.Alice, 3, Draw, Gain);
        game.SetTurn(game.Alice);
        (await Activate(game, game.Alice, walker, -2)).Should().BeTrue();

        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "1U", game.Services.Stack.GetAll().Single());
        await game.ResolveAsync();

        walker.GetEffectiveLoyalty().Should().Be(1, "the cost stays paid (CR 701.6b)");
        game.Alice.LifeTotal.Should().Be(20);
        (await Activate(game, game.Alice, walker, +1)).Should().BeFalse("it was activated this turn (CR 606.3)");
    }

    [Fact]
    public async Task AWalkerThatIsAlsoACreature_PaysWithItsCounters()
    {
        using var game = Game();
        var walker = Put(game, game.Alice, 3, Draw);
        game.Services.Effects.Register(new DefinedEffect(ContinuousEffectDef.Of(Selector.Source,
            new LayerPart.Type(TypeChange.Add(types: [CardType.Creature]))), Layer.Type, walker));
        game.Services.Effects.Register(new DefinedEffect(ContinuousEffectDef.Of(Selector.Source,
            new LayerPart.PtSet(new PtFormula(4, 4))), Layer.PT_SetBase, walker));
        game.SetTurn(game.Alice);

        (await Activate(game, game.Alice, walker, +1)).Should().BeTrue("summoning sickness stops {T} and attacking only (CR 302.6)");
        walker.GetEffectiveLoyalty().Should().Be(4);
        walker.GetEffectivePower().Should().Be(4);
    }

    // CR 602.2b, 601.2c, 608.2b: the target is chosen on activation, and a target that has left is not affected.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATargetIsChosenOnActivation_AndCheckedOnResolution(bool leaves)
    {
        using var game = Game();
        var walker = Put(game, game.Alice, 3, Grow);
        var bear = (Permanent)await game.EnterAsync(game.Bob, "Grizzly Bears");
        var other = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);

        game.Script(game.Alice).QueueTargets([bear]);
        (await Activate(game, game.Alice, walker, -1)).Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(2);
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        if (leaves) ScenarioKit.Leave(game, bear, ZoneType.Hand);
        await game.ResolveAsync();

        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(leaves ? 0 : 1);
        other.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0, "it was not the target");
        walker.GetEffectiveLoyalty().Should().Be(2, "the cost stays paid");
    }

    [Fact]
    public async Task WithNoLegalTarget_ItIsNotActivated_AndNothingIsPaid()
    {
        using var game = Game();
        var walker = Put(game, game.Alice, 3, Grow);
        game.SetTurn(game.Alice);

        (await Activate(game, game.Alice, walker, -1)).Should().BeFalse("there is no creature to target (CR 601.2c)");
        walker.GetEffectiveLoyalty().Should().Be(3);
        walker.LoyaltyAbilityActivatedThisTurn.Should().BeFalse();
    }

    // CR 606.4, 614.16: a cost is not an effect, so only a replacement that is not limited to effects changes it.
    [Theory]
    [InlineData("Doubling Season", 4)]
    [InlineData("Vorinclex, Monstrous Raider", 5)]
    public async Task APlusCostIsDoubledOnlyByAReplacementThatIsNotLimitedToEffects(string replacement, int loyalty)
    {
        using var game = Game();
        var walker = Put(game, game.Alice, 3, Draw);
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);
        game.SetTurn(game.Alice);

        (await Activate(game, game.Alice, walker, +1)).Should().BeTrue();
        walker.GetEffectiveLoyalty().Should().Be(loyalty);
    }

    [Fact]
    public async Task AForkActivatesItsOwnWalker_AndLeavesTheOriginalUnchanged()
    {
        using var game = Game();
        var walker = Put(game, game.Alice, 3, Draw, Gain);
        game.SetTurn(game.Alice);

        // A supplied-stack copy refuses every activated ability on the stack, so the copy is taken before the activation.
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var copy = (Permanent)fork.State.CardMap[walker.InstanceId];
        var alice = fork.State.PlayerFor(game.Alice);
        using (fork.Driver.Open())
        {
            (await fork.Driver.ActAsync(alice, new PriorityAction.ActivateLoyaltyAbility(Ability(copy, -2), []))).Should().BeTrue();
            await fork.Driver.PriorityRoundAsync();
        }

        alice.LifeTotal.Should().Be(23);
        copy.GetEffectiveLoyalty().Should().Be(1);
        game.Alice.LifeTotal.Should().Be(20);
        walker.GetEffectiveLoyalty().Should().Be(3);
        walker.LoyaltyAbilityActivatedThisTurn.Should().BeFalse();
    }

    [Theory]
    [InlineData("−X: You gain 3 life.", "Legendary Planeswalker — Walker")]
    [InlineData("+1: Draw a card.", "Legendary Creature — Human")]
    [InlineData("-2: You gain 3 life.", "Legendary Planeswalker — Walker")]
    [InlineData("+1: Untap eight target lands.", "Legendary Planeswalker — Walker")]
    public void AVariableCost_ANonPlaneswalker_AnUnprintedSign_OrAnUnreadEffect_IsNotRead(string line, string type) =>
        Grammar.Engine.ReadLine<LoyaltyAbilityDef>(line, Host(line, type), out _).Should().BeNull();

    [Fact]
    public void ADrawAndAGainOfTheFrameAreNoLineFamilysClaim()
    {
        foreach (var line in new[] { Draw, Gain })
            FamilyRegistry.LineFamily(Majik.Core.CardText.Families.LoyaltyLineFamily.FamilyName)
                .Read(Host(line), line).Should().BeNull("no game of the family plays it");
    }
}
