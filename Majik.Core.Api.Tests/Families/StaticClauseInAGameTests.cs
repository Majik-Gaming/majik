using FluentAssertions;
using Majik.Bot;
using Majik.TestSupport;
using Xunit;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticClauseInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void FirstStrikeFollowsTheInvadersCurrentControllersTurn(int seats)
    {
        const string name = "Ahn-Crop Invader";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.Generate(row);
        result.Refusals.Should().BeEmpty();
        var generated = result.Card!;
        var line = generated.Lines.Single(l => l.Line == 1);
        line.Reading.Family.Should().Be(ConditionalSelfStaticFamily.FamilyName);
        new ConditionalSelfStaticFamily().TryRender(line.Reading).Should().Be(PrintedLines.Of(row)[1].RecordText);

        using var game = Table(seats);
        var card = (Permanent)game.Place(game.Alice, (Permanent)DefinitionBuild.Build(generated.Definition, game.Alice));
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        card.HasEffectiveKeyword("First strike").Should().BeFalse();
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        card.HasEffectiveKeyword("First strike").Should().BeTrue();
        game.Services.Effects.Register(ControlEffects.Gain(card, game.Bob));
        card.HasEffectiveKeyword("First strike").Should().BeFalse();
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        card.HasEffectiveKeyword("First strike").Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ADeclaredCorsairUsesFlyingWhenBlockersAreChosen(int seats)
    {
        using var game = Table(seats);
        var corsair = Build(game, "Kitesail Corsair");
        var ground = game.Place(game.Bob, new Creature("Ground Guard", "", 3, 3));
        var reach = (Permanent)game.Place(game.Bob, "Giant Spider");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();

        corsair.HasEffectiveKeyword("Flying").Should().BeFalse();
        var combat = LiveAttack.Declare(game.Alice, game.Bob, corsair);
        corsair.HasEffectiveKeyword("Flying").Should().BeTrue();
        BlockLegality.CanBlock(ground, corsair, game.Services.Effects).Should().BeFalse();
        BlockLegality.CanBlock(reach, corsair, game.Services.Effects).Should().BeTrue();
        combat.RemoveFromCombat(corsair);
        corsair.HasEffectiveKeyword("Flying").Should().BeFalse();
        var entrant = Build(game, "Kitesail Corsair");
        combat.PutAttacking(entrant, AttackTarget.Player(game.Bob));
        entrant.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    [Fact]
    public void TheAttackForecastReadsIntrepidAcesPowerAfterItBlocks()
    {
        using var game = Table(2);
        var attacker = game.Place(game.Alice, new Creature("Ground Attacker", "", 2, 2));
        var ace = (Permanent)game.Place(game.Bob, "Intrepid Ace");
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();

        var combat = StaticCombatPolicy.For(game.Alice, forecastAttack: true)!.After([attacker]);
        combat.Damage(ace).Should().Be(ace.GetEffectivePower());
        var blocked = combat.WithBlocks(new BlockPlan([new(ace, attacker)]));
        blocked.Damage(ace).Should().Be(combat.Damage(ace) - 2);
        ace.GetEffectivePower().Should().Be(combat.Damage(ace));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void LosingAnEquipmentMakesMarkedDamageLethal(int seats)
    {
        using var game = Table(seats);
        var champion = Build(game, "Dwarfhold Champion");
        var equipment = (Permanent)game.Place(game.Alice, "Bonesplitter");
        using var scope = game.Game.EnterScope();
        var baseToughness = champion.GetEffectiveToughness();
        equipment.AttachTo(champion);
        champion.GetEffectiveToughness().Should().Be(baseToughness + 2);
        DamageFunnel.Deal(champion, baseToughness, equipment, events: game.Services.EventBus);
        game.CheckStateBasedActions();
        champion.IsPresentOnBattlefield.Should().BeTrue();

        game.Leave(equipment, ZoneType.Graveyard);
        game.CheckStateBasedActions();
        champion.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void WeakstoneReducesBothPlayersAttackersAndPrintsSignedZero(int seats)
    {
        using var game = Table(seats);
        Build(game, "Weakstone");
        var alice = game.Place(game.Alice, new Creature("Attacker One", "", 3, 4));
        var bob = game.Place(game.Bob, new Creature("Attacker Two", "", 3, 4));
        using var scope = game.Game.EnterScope();
        foreach (var (attacker, defender) in new[] { (alice, game.Bob), (bob, game.Alice) })
        {
            var controller = attacker.Controller!;
            game.SetTurn(controller, StepStateType.DeclareAttackers);
            LiveAttack.Declare(controller, defender, attacker);
            StaticBonusProof.Stats(attacker).Should().Be((2, 4));
            LiveAttack.End(controller);
            StaticBonusProof.Stats(attacker).Should().Be((3, 4));
        }
        var row = EmbeddedCardRepository.Shared.GetByName("Weakstone")!;
        var family = new StaticBonusFamily();
        family.TryRender(family.Read(row, PrintedLines.Of(row)[1])!).Should().Be("Attacking creatures get -1/-0.");
    }

    [Theory]
    [InlineData("Dive — During your turn, this creature has flying and draws a card.")]
    [InlineData("This creature gets +2/-0 as long as it's attacking an opponent.")]
    [InlineData("This creature has flying as long as it has a counter on it.")]
    [InlineData("As long as this creature is equipped, it gets +2/+0 and can't be sacrificed.")]
    [InlineData("During turns other than yours, this creature gets +0/+2 until end of turn.")]
    public void AnUnknownRiderRefusesTheEntireClause(string text)
    {
        var row = new CardEntity { Name = "Fixture Guard", TypeLine = "Creature", OracleText = text };
        new ConditionalSelfStaticFamily().Read(row, PrintedLines.Of(row)[1]).Should().BeNull();
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsAttackWithFlyingThatStartsAfterDeclaration(int seats, bool clientBot)
    {
        using var game = Table(seats);
        var corsair = Build(game, "Kitesail Corsair");
        corsair.ClearSummoningSickness();
        foreach (var defender in game.Players.Where(p => p != game.Alice))
            game.Place(defender, new Creature("Ground Guard", "", 3, 3));
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        using var scope = game.Game.EnterScope();
        var concealed = game.Place(game.Bob, "Forest", ZoneType.Hand);
        var exchange = game.Place(game.Bob, "Lightning Bolt", ZoneType.Library);
        var request = new AttackRequest(game.Alice, [corsair], game.Players, game.Services.Effects, game.Services.AttackRestrictions);

        corsair.HasEffectiveKeyword("Flying").Should().BeFalse();
        var plan = await Ask();
        plan.Attackers.Should().ContainSingle(attack => attack.Attacker == corsair);
        request.Check(plan).Should().BeNull();
        game.Services.Zones.MoveCard(concealed, ZoneType.Hand, ZoneType.Library, game.Bob);
        game.Services.Zones.MoveCard(exchange, ZoneType.Library, ZoneType.Hand, game.Bob);
        (await Ask()).Attackers.Should().Equal(plan.Attackers);
        corsair.HasEffectiveKeyword("Flying").Should().BeFalse("forecasting does not alter the real declaration");
        corsair.IsTapped.Should().BeFalse();

        Task<CombatPlan> Ask()
        {
            IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
            return bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);
        }
    }

    [Theory]
    [InlineData("Leap Strike — During your turn, Fixture Guard has flying and first strike.")]
    [InlineData("As long as this creature is untapped, it gets -0/+2.")]
    [InlineData("This creature gets +2/-0 as long as it's attacking.")]
    public void ThePrintedReferenceLabelAndLexicalSignsRoundTrip(string text)
    {
        var row = new CardEntity { Name = "Fixture Guard", TypeLine = "Legendary Creature", OracleText = text };
        var family = new ConditionalSelfStaticFamily();
        var reading = family.Read(row, PrintedLines.Of(row)[1]);
        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(text);
        family.Uncite(family.Cite(reading!), row).Should().Be(reading);
    }

    [Theory]
    [InlineData(17, true)]
    [InlineData(43, false)]
    public async Task SeededFourSeatGamesFinishWithConditionalCreaturesInCombat(int seed, bool clientStarts)
    {
        using var game = new TestGame(carol: new(), dave: new(), seed: seed);
        var corsair = Build(game, "Kitesail Corsair");
        Build(game, "Hardy Veteran");
        Build(game, "Weakstone");
        foreach (var player in game.Players)
        {
            var clientBot = (player == game.Alice) == clientStarts;
            game.SetAgent(player, clientBot
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            var cards = ReferenceEquals(player, game.Alice) ? 12 : 6;
            for (var i = 0; i < cards; i++) game.Place(player, "Forest", ZoneType.Library);
            if (player != game.Alice) game.Place(player, new Creature("Ground Guard", "", 0, 4));
        }

        var combat = game.Record<CombatDamageDealtEvent>();
        using var faults = EngineDiagnostics.Collect();
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound);
        faults.Faults.Should().BeEmpty();
        game.Players.Should().ContainSingle(player => !player.HasLost);
        combat.Should().Contain(hit => hit.SourceCard == corsair);
    }

    [Fact]
    public async Task LosingDoubleStrikeBetweenStepsDoesNotDealRegularDamage()
    {
        using var game = Table(4);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var duelist = Build(game, "Kor Duelist");
        var equipment = (Permanent)game.Place(game.Alice, "Bonesplitter");
        using var scope = game.Game.EnterScope();
        equipment.AttachTo(duelist);
        duelist.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(duelist, game.Bob)]));
        var removed = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.Leave(equipment, ZoneType.Graveyard);
            removed = true;
            duelist.HasEffectiveKeyword("Double strike").Should().BeFalse();
            return PriorityAction.Pass;
        });

        var damage = game.Record<CombatDamageDealtEvent>();
        await game.RunTurnAsync(game.Alice);

        removed.Should().BeTrue();
        damage.Where(hit => hit.SourceCard == duelist).Should().ContainSingle();
    }

    [Fact]
    public void RemovingTheAttackerFromCombatInAForkDoesNotChangeItsParent()
    {
        using var game = Table(4);
        var card = Build(game, "Kitesail Corsair");
        using var scope = game.Game.EnterScope();
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        LiveAttack.Declare(game.Alice, game.Bob, card);
        var fork = GameStateCloner.Clone(game.Players);
        fork.IsComplete.Should().BeTrue();
        var copy = (Permanent)fork.CardMap[card.InstanceId];
        using (copy.Controller!.Game!.EnterScope())
        {
            copy.HasEffectiveKeyword("Flying").Should().BeTrue();
            CombatStatus.Of(copy)!.RemoveFromCombat(copy);
            copy.HasEffectiveKeyword("Flying").Should().BeFalse();
        }
        card.HasEffectiveKeyword("Flying").Should().BeTrue();
    }

    private static TestGame Table(int seats) =>
        new(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);

    private static Permanent Build(TestGame game, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.Generate(row);
        result.Refusals.Should().BeEmpty();
        return (Permanent)game.Place(game.Alice, (Permanent)DefinitionBuild.Build(result.Card!.Definition, game.Alice));
    }
}
