using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(RetainColoredManaFamily.FamilyName, DiesOptionalManaReflexiveDamageFamily.FamilyName)]
public sealed partial class LeylineTyrantInAGameTests
{
    private const string Tyrant = "Leyline Tyrant";
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Tyrant;

    [Theory]
    [InlineData("ordinary", true)]
    [InlineData("nested", false)]
    [InlineData("quoted", false)]
    [InlineData("modal", false)]
    public void BothReadersRequireAnOrdinaryPrintedParagraph(string shape, bool supported)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Tyrant)!;
        WholeLineFamily[] families = [new RetainColoredManaFamily(), new DiesOptionalManaReflexiveDamageFamily()];
        foreach (var (family, text) in families.Zip(card.OracleText!.Split('\n').Skip(1)))
        {
            var oracle = shape switch
            {
                "nested" => $"2+ | Flying\n{text}",
                "quoted" => $"This creature has \"\n{text}\n\"",
                "modal" => $"Choose one —\n• {text}",
                _ => text,
            };
            var occurrence = new CardEntity { Name = Tyrant, TypeLine = card.TypeLine, OracleText = oracle };
            var reading = family.Read(occurrence, text);
            Assert.Equal(supported, reading is not null);
            if (reading is not null)
                Assert.Equal(text, family.TryRender(reading));
        }
    }

    [Fact]
    public async Task TheRetentionRuleFollowsTheControllerAndTheCopiableAbility()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var tyrant = Put(game, you);
        var fourth = game.Players[3];
        var copy = Assert.Single(await TokenFactory.CreateCopiesAsync(tyrant, game.Bob,
            ResolutionContext.For(game.Bob, game.Script(game.Bob), game.Context(game.Bob), chosenTargets: null)));
        game.Services.Effects.Register(ControlEffects.Gain(tyrant, fourth));
        foreach (var player in game.Players)
        {
            game.AddMana(player, "RU");
            player.EmptyManaPool(ManaDuration.Step);
        }
        game.Players.Select(p => (p.ManaPool.Red, p.ManaPool.Blue)).Should().Equal((0, 0), (1, 0), (0, 0), (1, 0));

        game.Services.Effects.Register(AbilityEffects.LoseAll(tyrant));
        game.Leave(copy, ZoneType.Exile);
        foreach (var player in game.Players) player.EmptyManaPool(ManaDuration.Step);
        game.Players.Should().OnlyContain(p => p.ManaPool.IsEmpty);
        game.Services.Triggers.PendingCount.Should().Be(0);
    }

    [Fact]
    public void RetentionRetiresOnlyExpiredDurationsAndKeepsTheManaUnitsInOrder()
    {
        using var game = new TestGame();
        var player = game.Alice;
        var tyrant = Put(game, player);
        var source = game.Place(player, "Snow-Covered Mountain");
        var restriction = new SpendRestriction("spells", static _ => true);
        var rider = new ManaRider("on spend", static _ => { });
        var combat = Assert.Single(player.AddManaToPool(ManaCost.Parse("R"), source.Ref, ManaDuration.Combat, restriction, rider));
        var turn = Assert.Single(player.AddManaToPool(ManaCost.Parse("R"), source.Ref, ManaDuration.Turn, restriction, rider));
        var step = Assert.Single(player.AddManaToPool(ManaCost.Parse("R"), source.Ref, ManaDuration.Step));
        player.AddManaToPool(ManaCost.Parse("U"), source.Ref, ManaDuration.Combat);
        combat.Snow.Should().BeTrue();

        player.EmptyManaPool(ManaDuration.Step);
        player.ManaPool.Units.Take(3).Should().Equal(combat, turn, step);
        player.ManaPool.Units.Should().HaveCount(4);

        player.EmptyManaPool(ManaDuration.Combat);
        var keptCombat = combat with { Lasts = ManaDuration.Step };
        player.ManaPool.Units.Should().Equal(keptCombat, turn, step);
        player.ManaPool.Units[0].Restriction.Should().BeSameAs(restriction);
        player.ManaPool.Units[0].Rider.Should().BeSameAs(rider);

        game.Leave(tyrant, ZoneType.Exile);
        player.EmptyManaPool(ManaDuration.Step);
        player.ManaPool.Units.Should().Equal(turn);
        player.EmptyManaPool(ManaDuration.Turn);
        player.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, 0, false)]
    [InlineData(true, 0, true)]
    [InlineData(true, 2, true)]
    public async Task RefusingAndPayingZeroAreDifferentAndThePaidDamageWaitsForATarget(
        bool accept, int amount, bool fires)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var tyrant = Put(game, game.Alice);
        var original = tyrant.Ref;
        var mountain = (Permanent)game.Place(game.Alice, "Mountain");
        var target = game.Players[3];
        var damage = game.Record<DamageDealtEvent>();
        var choices = game.Script(game.Alice);
        choices.QueueYesNo(accept);
        choices.QueueX(amount);
        if (amount > 0) choices.QueueManaFrom(mountain);
        game.Alice.AddManaToPool(ManaCost.Parse("RU"), mountain.Ref, ManaDuration.Step);
        var restricted = Assert.Single(game.Alice.AddManaToPool(ManaCost.Parse("R"), mountain.Ref, ManaDuration.Step,
            restriction: new SpendRestriction("spells", static _ => true)));
        game.Leave(tyrant, ZoneType.Graveyard);
        await StackPending(game);

        var parent = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        parent.IsReflexive.Should().BeFalse();
        parent.TargetRequests.Should().BeEmpty();
        parent.SourceObject.Should().Be(original);
        await ResolveTop(game);

        damage.Should().BeEmpty();
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(fires ? 1 : 0);
        game.Alice.ManaPool.Units.Should().Contain(restricted);
        game.Alice.ManaPool.CountsFor(ManaSpendContext.None).Red.Should().Be(amount == 0 ? 1 : 0);
        game.Alice.ManaPool.Blue.Should().Be(1);
        mountain.IsTapped.Should().Be(amount > 0);
        choices.TargetRequestsSeen.Should().BeEmpty();
        if (!fires) return;

        choices.QueueTargets([target]);
        await StackPending(game);
        var reflexive = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        reflexive.IsReflexive.Should().BeTrue();
        reflexive.SourceObject.Should().Be(original);
        reflexive.Controller.Should().BeSameAs(game.Alice);
        Assert.Same(target, Assert.Single(Assert.Single(reflexive.ChosenTargets)));
        damage.Should().BeEmpty();
        await ResolveTop(game);

        target.LifeTotal.Should().Be(20 - amount);
        if (amount == 0) damage.Should().BeEmpty();
        else damage.Should().ContainSingle().Which.Amount.Should().Be(amount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheReflexiveOccurrenceSurvivesAForkAndAStolenReenteredSource(bool stacked)
    {
        using var game = new TestGame(carol: new());
        var tyrant = Put(game, game.Alice);
        var target = (Permanent)game.Place(game.Carol, "Darksteel Myr");
        var source = tyrant.Ref;
        game.Services.Effects.Register(ControlEffects.Gain(tyrant, game.Bob));
        game.Services.Effects.Register(AbilityEffects.AnimatedKeyword(tyrant, "Lifelink", untilEndOfTurn: true));
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(target, 1));
        game.AddMana(game.Bob, "RRR");
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueX(3);
        game.Leave(tyrant, ZoneType.Graveyard);
        await StackPending(game);
        Assert.Same(game.Bob, game.Services.Stack.Top!.Controller);
        game.Services.Zones.MoveCard(tyrant, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
        tyrant.Ref.Should().NotBe(source);
        await ResolveTop(game);
        if (stacked) await ChooseTarget(game, game.Bob, target);

        var agents = new Dictionary<string, ScriptedAgent>();
        var fork = SandboxGame.From(game.Players, new GameRandom(731), seat =>
        {
            var answer = new ScriptedAgent { PlainAnswers = true };
            agents.Add(seat.Name, answer);
            return answer;
        }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();
        fork.Game.Services.Triggers.PendingCount.Should().Be(stacked ? 0 : 1);
        fork.Game.Services.Stack.Count.Should().Be(stacked ? 1 : 0);
        var copiedTarget = (Permanent)fork.State.CardMap[target.InstanceId];
        if (!stacked) agents[game.Bob.Name].QueueTargets([copiedTarget]);

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        copiedTarget.MarkedDamage.Should().Be(2);
        fork.State.PlayerFor(game.Bob).LifeTotal.Should().Be(22);
        target.MarkedDamage.Should().Be(0);
        if (!stacked) await ChooseTarget(game, game.Bob, target);
        await ResolveTop(game);
        target.MarkedDamage.Should().Be(2);
        game.Bob.LifeTotal.Should().Be(22);
        game.Alice.LifeTotal.Should().Be(20);
        game.Services.TurnState.WasDealtDamageBy(target.Ref, source, combat: false).Should().BeTrue();
        game.Services.TurnState.WasDealtDamageBy(target.Ref, tyrant.Ref, combat: false).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyKeepsThePaidAmountAndAnnouncesItsTargetsOnce(bool retarget)
    {
        using var game = new TestGame(carol: new());
        var tyrant = Put(game, game.Alice);
        var announced = game.Record<TargetsChosenEvent>();
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueX(2);
        game.Leave(tyrant, ZoneType.Graveyard);
        await StackPending(game);
        await ResolveTop(game);
        await ChooseTarget(game, game.Alice, game.Bob);
        var stack = game.Services.Stack;
        var original = new StackEntry(stack.Top!, stack.TopEntryId!.Value);
        var chosen = retarget ? game.Carol : game.Bob;
        if (retarget) game.Script(game.Bob).QueueTargets([chosen]);
        var decisions = retarget ? Majik.Core.Decisions.AgentDecisions.Of(game.Script(game.Bob)) : null;
        var copy = await OntoTheStack.CopyReflexiveAsync(stack, original, game.Bob, game.Services.EventBus,
            game.Context(game.Bob), decisions);

        copy.SourceObject.Should().Be(((TriggeredAbility)original.Object).SourceObject);
        copy.Controller.Should().BeSameAs(game.Bob);
        copy.Id.Should().NotBe(original.Object.Id);
        Assert.Same(chosen, Assert.Single(Assert.Single(copy.ChosenTargets)));
        Assert.Same(game.Bob, Assert.Single(Assert.Single(((TriggeredAbility)original.Object).ChosenTargets)));
        announced.Select(e => e.StackObject).Should().Equal(original.Object, copy);
        announced.Select(e => Assert.IsType<Target>(e.Targets.Single()).TargetObject).Should().Equal(game.Bob, chosen);
        announced.Select(e => e.TargetingEntry!.Id).Should().Equal(original.EntryId, stack.TopEntryId!.Value);
        await game.ResolveAsync();
        game.Players.Select(p => p.LifeTotal).Should().Equal(retarget ? new[] { 20, 18, 18 } : new[] { 20, 16, 20 });
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task ARedPaymentOnlyATreasureCanMakeIsStillOffered()
    {
        using var game = new TestGame();
        var tyrant = Put(game, game.Alice);
        var treasure = TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        var answers = game.Script(game.Alice);
        answers.QueueYesNo(true);
        answers.QueueX(1);
        answers.QueueManaFrom(treasure);
        game.Leave(tyrant, ZoneType.Graveyard);
        await StackPending(game);
        await ResolveTop(game);

        treasure.Zone.Should().NotBe(ZoneType.Battlefield);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        await ChooseTarget(game, game.Alice, game.Bob);
        await ResolveTop(game);
        game.Bob.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task AResponseRemovesTheTargetWithoutRefundingTheCompletedPayment()
    {
        using var game = new TestGame();
        var tyrant = Put(game, game.Alice);
        var target = game.Place(game.Bob, "Darksteel Myr");
        var damage = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueX(2);
        game.Leave(tyrant, ZoneType.Graveyard);
        await StackPending(game);
        await ResolveTop(game);
        await ChooseTarget(game, game.Alice, target);
        var answer = game.Place(game.Bob, "Path to Exile", ZoneType.Hand);
        game.AddMana(game.Bob, "W");
        game.Script(game.Bob).QueueYesNo(false);
        (await game.CastAsync(game.Bob, answer, target)).Should().BeTrue();

        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Exile);
        damage.Should().BeEmpty();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    private static Permanent Put(TestGame game, Player player) => (Permanent)game.Place(player, Tyrant);

    private static async Task ChooseTarget(TestGame game, Player by, object target)
    {
        game.Script(by).QueueTargets([target]);
        await StackPending(game);
    }

    private static async Task StackPending(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
    }

    private static async Task ResolveTop(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
    }
}
