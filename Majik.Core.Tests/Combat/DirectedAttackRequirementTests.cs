using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Combat;

/// <summary>
/// "Attacks that player this combat if able", made by a resolved ability (CR 508.1d, 511.2). The creature's ability
/// triggers at the beginning of each combat and a test-only instruction chooses the player, standing in for the
/// choice step that comes first on a printed card.
/// </summary>
public sealed class DirectedAttackRequirementTests
{
    private sealed record ChoosePlayer(Func<Guid> Who, EffectDef Then) : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context) =>
            Then.Resolve(context.WithChosenPlayer(
                context.Controller.Game!.PlayersAsSetUp.Single(p => p.Id == Who())));
    }

    private static TestGame Table(int seats = 3)
    {
        var deck = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest"]);
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null);
    }

    /// <summary>A 2/2 whose beginning-of-combat ability makes it attack each player <paramref name="chooses"/> names,
    /// one ability for each.</summary>
    private static Creature Hellion(TestGame table, Player controller, params Func<Guid>[] chooses)
    {
        var definition = CardDefinition.Creature("Fixture Hellion", "", 2, 2);
        foreach (var chosen in chooses)
            definition.WithAbility(new TriggeredAbilityDef(new TriggerDef.EachCombat(),
                new ChoosePlayer(chosen, new EffectDef.AttackChosenPlayerThisCombat(Affected.ThisObject.ThisCreature))));
        return table.Place(controller, (Creature)DefinitionBuild.Build(definition.Build(), controller));
    }

    private static Func<Guid> To(Player player)
    {
        var id = player.Id;
        return () => id;
    }

    private static async Task<AttackRequest> BeginCombat(TestGame table, Player active, params Permanent[] eligible)
    {
        table.SetTurn(active);
        await table.BeginStepAsync(StepStateType.BeginningOfCombat);
        return Request(table, active, eligible);
    }

    private static AttackRequest Request(TestGame table, Player active, params Permanent[] eligible) =>
        new(active, eligible, table.Players, table.Services.Effects, table.Services.AttackRestrictions);

    private static CombatPlan At(Permanent creature, object defender) => new([new(creature, defender)]);

    private static int Obeyed(AttackRequest request, Permanent creature, object defender) =>
        request.RequirementsObeyed(creature, defender);

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheOfferTheJudgeAndTheRepairSendItAtTheChosenPlayer(int seats)
    {
        using var table = Table(seats);
        var a = table.Alice;
        var chosen = table.Players[seats - 1];
        var creature = Hellion(table, a, To(chosen));

        var request = await BeginCombat(table, a, creature);

        Assert.Same(creature, Assert.Single(request.MustAttack));
        Assert.Equal(1, request.RequirementsToObey);
        foreach (var other in table.Players.Where(p => !ReferenceEquals(p, a)))
            Assert.Equal(ReferenceEquals(other, chosen) ? 1 : 0, Obeyed(request, creature, other));
        Assert.Null(request.Check(At(creature, chosen)));
        Assert.NotNull(request.Check(CombatPlan.None));
        foreach (var other in table.Players.Where(p => !ReferenceEquals(p, a) && !ReferenceEquals(p, chosen)))
            Assert.NotNull(request.Check(At(creature, other)));
        var repaired = Assert.Single(request.Repair(CombatPlan.None).Attackers);
        Assert.Same(chosen, repaired.DefendingPlayerOrPlaneswalker);
    }

    [Fact]
    public async Task AttackingThatPlayersPlaneswalkerDoesNotObeyIt()
    {
        using var table = Table();
        var a = table.Alice;
        var creature = Hellion(table, a, To(table.Carol));
        var walker = table.Place(table.Carol, new Planeswalker("Jace", "2UU", startingLoyalty: 3));

        var request = await BeginCombat(table, a, creature);

        Assert.Equal(0, Obeyed(request, creature, walker));
        Assert.NotNull(request.Check(At(creature, walker)));
        Assert.Null(request.Check(At(creature, table.Carol)));
    }

    [Fact]
    public async Task AnAttackThatCostsManaIsNotRequired()
    {
        using var table = Table();
        var a = table.Alice;
        var creature = Hellion(table, a, To(table.Carol));
        table.Enter(table.Carol, "Ghostly Prison");

        var request = await BeginCombat(table, a, creature);

        Assert.Empty(request.MustAttack);
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Null(request.Check(CombatPlan.None));
        Assert.Null(request.Check(At(creature, table.Bob)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PayingToObeyOneRequirementDoesNotExcuseAFreeOne(bool goaded)
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        for (var i = 0; i < 4; i++) table.Enter(a, "Forest");
        table.Enter(c, "Ghostly Prison");
        var taxed = goaded ? Hellion(table, a) : Hellion(table, a, To(c));
        if (goaded) Assert.True(table.Game.Goad(b, taxed));
        var free = Hellion(table, a, To(b));
        var request = await BeginCombat(table, a, taxed, free);
        var paidAlone = At(taxed, c);

        Assert.NotNull(request.Check(paidAlone));
        Assert.Null(request.Check(new([new(taxed, c), new(free, b)])));
        var repaired = request.Repair(paidAlone);
        Assert.Null(request.Check(repaired));
        Assert.Same(b, Assert.Single(repaired.Attackers, d => ReferenceEquals(d.Attacker, free)).DefendingPlayerOrPlaneswalker);
    }

    [Fact]
    public async Task ACreatureThatCantAttackThatPlayerMayStayHomeOrAttackAnother()
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var creature = Hellion(table, a, To(c));
        var walker = table.Place(c, new Planeswalker("Jace", "2UU", startingLoyalty: 3));
        table.Place(c, "Island");
        table.Services.Effects.Register(RuleEffects.ForbidsAttackThisTurn(creature, AttackedKinds.Player,
            ObjectFilter.For(PlayerRef.DefendingPlayer, ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island)))));

        var request = await BeginCombat(table, a, creature);

        Assert.Empty(request.MustAttack);
        Assert.Null(request.Check(CombatPlan.None));
        Assert.Null(request.Check(At(creature, b)));
        Assert.Null(request.Check(At(creature, walker)));
        Assert.NotNull(request.Check(At(creature, c)));
    }

    [Fact]
    public async Task OneThatCantAttackAloneIsRequiredOnlyBesideAnother()
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var creature = Hellion(table, a, To(c));
        creature.AddAbility(new KeywordAbility(CombatDeclarationRules.CantAttackAloneKeyword, creature, a));
        var other = Hellion(table, a);

        var lone = await BeginCombat(table, a, creature);
        Assert.Equal(0, lone.RequirementsToObey);
        Assert.Null(lone.Check(CombatPlan.None));

        var both = Request(table, a, creature, other);
        Assert.NotNull(both.Check(CombatPlan.None));
        Assert.NotNull(both.Check(new([new(creature, b), new(other, c)])));
        Assert.Null(both.Check(new([new(creature, c), new(other, b)])));
        Assert.Null(both.Check(both.Repair(CombatPlan.None)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnObjectThatLeftBeforeItResolvesGetsNoRequirement(bool returns)
    {
        using var table = Table();
        var (a, c) = (table.Alice, table.Carol);
        Creature creature = null!;
        creature = Hellion(table, a, () =>
        {
            table.Services.Zones.MoveCardTo(creature, ZoneType.Exile);
            if (returns) table.Services.Zones.MoveCardTo(creature, ZoneType.Battlefield);
            return c.Id;
        });

        var request = await BeginCombat(table, a, creature);

        Assert.Equal(returns ? ZoneType.Battlefield : ZoneType.Exile, creature.Zone);
        Assert.Equal(0, Obeyed(request, creature, c));
        Assert.False(table.Services.Effects.HasDirectedAttack(creature));
    }

    [Fact]
    public void TheCountIsExactWhenEffectsEndAndGoOnAgain()
    {
        using var table = Table();
        var (a, c) = (table.Alice, table.Carol);
        var creature = Hellion(table, a);
        var effects = table.Services.Effects;
        var (first, second) = (RuleEffects.MustAttackPlayerThisCombat(creature, c), RuleEffects.MustAttackPlayerThisCombat(creature, c));
        effects.Register(first);
        effects.Register(second);
        Assert.Equal(2, effects.DirectedAttacksObeyed(creature, c));

        effects.Unregister(first);
        effects.Unregister(first);
        Assert.Equal(1, effects.DirectedAttacksObeyed(creature, c));
        effects.Resume(first);
        effects.Resume(first);
        Assert.Equal(2, effects.DirectedAttacksObeyed(creature, c));

        effects.ExpireEndOfCombat();
        effects.ExpireEndOfCombat();
        Assert.False(effects.HasDirectedAttack(creature));
        effects.Register(RuleEffects.MustAttackPlayerThisCombat(creature, c));
        Assert.Equal(1, effects.DirectedAttacksObeyed(creature, c));
    }

    [Fact]
    public async Task ACreatureThatCantAttackIsNotRequired()
    {
        using var table = Table();
        var a = table.Alice;
        var creature = Hellion(table, a, To(table.Carol));
        var request = await BeginCombat(table, a, creature);
        table.Services.Effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, creature));

        Assert.Empty(request.MustAttack);
        Assert.Equal(0, request.RequirementsToObey);
        Assert.Null(request.Check(CombatPlan.None));
    }

    [Fact]
    public async Task ATappedCreatureStaysHomeAndTheRequirementStillEndsWithTheCombat()
    {
        using var table = Table();
        var a = table.Alice;
        var creature = Hellion(table, a, To(table.Carol));
        creature.Tap();
        var attacks = table.Record<CreatureAttacksEvent>();
        var seen = new List<int>();
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType is StepStateType.DeclareAttackers or StepStateType.PostCombatMain)
                seen.Add(Obeyed(Request(table, a, creature), creature, table.Carol));
        });

        await table.PlayOnAsync(a, turn: 2, lastTurn: 2);

        Assert.Empty(attacks);
        Assert.Equal([1, 0], seen);
    }

    [Fact]
    public async Task TheSamePlayerChosenTwiceCountsTwice()
    {
        using var table = Table();
        var a = table.Alice;
        var creature = Hellion(table, a, To(table.Carol), To(table.Carol));

        var request = await BeginCombat(table, a, creature);

        Assert.Equal(2, Obeyed(request, creature, table.Carol));
        Assert.Equal(2, request.RequirementsToObey);
    }

    [Fact]
    public async Task TwoDifferentPlayersAreTheAttackersChoice()
    {
        using var table = Table(4);
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Players[3]);
        var creature = Hellion(table, a, To(b), To(c));

        var request = await BeginCombat(table, a, creature);

        Assert.Null(request.Check(At(creature, b)));
        Assert.Null(request.Check(At(creature, c)));
        Assert.NotNull(request.Check(At(creature, d)));
        Assert.Equal(1, request.RequirementsToObey);
    }

    [Fact]
    public async Task ItAddsToGoadAndToAttacksEachCombat()
    {
        using var table = Table(4);
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Players[3]);
        var creature = Hellion(table, a, To(b));
        creature.AddAbility(new KeywordAbility("AttacksEachCombat", creature, a));
        Assert.True(table.Game.Goad(b, creature));

        var request = await BeginCombat(table, a, creature);

        // Bob: the directed one, goad's "attacks", "each combat". Carol and Dave: goad's two and "each combat".
        Assert.Equal(3, Obeyed(request, creature, b));
        Assert.Equal(3, Obeyed(request, creature, c));
        Assert.Equal(3, Obeyed(request, creature, d));
        Assert.Equal(3, request.RequirementsToObey);
    }

    [Fact]
    public async Task ItLastsOneCombatAndEachExtraCombatStartsAfresh()
    {
        using var table = Table();
        var a = table.Alice;
        var combat = 0;
        var creature = Hellion(table, a, () => combat == 1 ? table.Bob.Id : table.Carol.Id);
        table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        var seen = new List<(int Bob, int Carol)>();
        var after = new List<int>();
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.BeginningOfCombat) combat++;
            if (step.StepType == StepStateType.EndOfCombat) creature.Untap();
            var request = Request(table, a, creature);
            if (step.StepType == StepStateType.DeclareAttackers)
                seen.Add((Obeyed(request, creature, table.Bob), Obeyed(request, creature, table.Carol)));
            if (step.StepType == StepStateType.PostCombatMain) after.Add(request.RequirementsToObey);
        });
        var attacks = table.Record<CreatureAttacksEvent>();

        await table.PlayOnAsync(a, turn: 2, lastTurn: 2);

        Assert.Equal([(1, 0), (0, 1)], seen);
        Assert.Equal([0], after);
        Assert.Equal([table.Bob, table.Carol], attacks.Select(e => e.DefendingPlayerOrPlaneswalker));
    }

    [Fact]
    public async Task MadeWithNoAttackItIsGoneBeforeTheNextCombat()
    {
        using var table = Table();
        var a = table.Alice;
        var creature = Hellion(table, a);
        table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        var seen = new List<int>();
        var combat = 0;
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.BeginningOfCombat && ++combat == 1)
                table.Services.Effects.Register(RuleEffects.MustAttackPlayerThisCombat(creature, table.Carol));
            if (step.StepType == StepStateType.BeginningOfCombat && combat == 2)
                seen.Add(Obeyed(Request(table, a, creature), creature, table.Carol));
        });
        creature.Tap();

        await table.PlayOnAsync(a, turn: 2, lastTurn: 2);

        Assert.Equal([0], seen);
    }

    [Fact]
    public async Task ANewObjectHasNoRequirementAndTheNewControllerCannotAttackThemselves()
    {
        using var table = Table();
        var a = table.Alice;
        var creature = Hellion(table, a, To(table.Carol));
        var other = Hellion(table, a);
        var request = await BeginCombat(table, a, creature, other);
        Assert.Equal(0, Obeyed(request, other, table.Carol));

        creature.ChangeController(table.Carol);
        var stolen = Request(table, table.Carol, creature);
        Assert.Empty(stolen.MustAttack);

        creature.ChangeController(a);
        table.Services.Zones.MoveCardTo(creature, ZoneType.Exile);
        table.Services.Zones.MoveCardTo(creature, ZoneType.Battlefield);
        Assert.Equal(0, Obeyed(request, creature, table.Carol));
        Assert.Empty(request.MustAttack);
    }

    [Fact]
    public async Task APlayerWhoLeftIsNotAttackedAndNothingIsRequired()
    {
        using var table = Table(4);
        var a = table.Alice;
        var creature = Hellion(table, a, To(table.Carol));
        var request = await BeginCombat(table, a, creature);

        _ = table.Game.ConcedeWhenNextChecked(table.Carol);
        table.CheckStateBasedActions();

        Assert.True(table.Carol.HasLost);
        Assert.Empty(request.MustAttack);
        Assert.Null(request.Check(CombatPlan.None));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheBotsAttackTheChosenPlayer(int seats)
    {
        foreach (var bot in new Func<IPlayerAgent>[] { () => new HeuristicBotAgent(), () => new DeterministicBotAgent() })
        {
            using var table = Table(seats);
            var a = table.Alice;
            var chosen = table.Players[seats - 1];
            Hellion(table, a, To(chosen));
            table.SetAgent(a, bot());
            var attacks = table.Record<CreatureAttacksEvent>();

            await table.PlayOnAsync(a, turn: 2, lastTurn: 2);

            Assert.Same(chosen, Assert.Single(attacks).DefendingPlayerOrPlaneswalker);
        }
    }

    [Fact]
    public async Task AForkCarriesItWithItsOwnPlayerAndEndsItOnItsOwn()
    {
        using var table = Table(4);
        var (a, c) = (table.Alice, table.Carol);
        var creature = Hellion(table, a, To(c));
        var original = await BeginCombat(table, a, creature);

        var fork = SandboxGame.From(table.Players, new GameRandom(1), _ => new DeterministicBotAgent(),
            cardRepo: table.Services.Cards);
        var forkA = fork.State.PlayerFor(a);
        var forkC = fork.State.PlayerFor(c);
        var forkCreature = (Permanent)fork.State.CardMap[creature.InstanceId];
        var forked = new AttackRequest(forkA, [forkCreature], fork.Game.Players, fork.Game.Services.Effects,
            fork.Game.Services.AttackRestrictions);

        Assert.NotSame(c, forkC);
        Assert.Equal(1, forked.RequirementsObeyed(forkCreature, forkC));
        Assert.Contains(forkC, forked.Defenders);
        Assert.DoesNotContain(c, forked.Defenders);
        using (fork.Driver.Open()) fork.Game.Services.Effects.ExpireEndOfTurn();

        Assert.Equal(0, forked.RequirementsObeyed(forkCreature, forkC));
        Assert.Equal(1, original.RequirementsObeyed(creature, c));
    }
}
