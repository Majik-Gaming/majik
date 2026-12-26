using System.Collections.Immutable;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using WholeCardGame = Majik.Core.Api.Tests.WholeCards.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupAttackRequirementInAGameTests
{
    private const string Graaz = "Graaz, Unstoppable Juggernaut";

    [Fact]
    public async Task OnlyTheOpposingTeamIsRequiredToAttack()
    {
        var teams = ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1);
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        Put(game, game.Alice, "Angler Turtle");
        var teammate = Put(game, game.Bob, "Grizzly Bears");
        var opponent = Put(game, game.Carol, "Hill Giant");

        Assert.Empty(Request(game, game.Bob).MustAttack);
        Assert.Equal([opponent], Request(game, game.Carol).MustAttack);
        game.Script(game.Bob).QueueAttackers(CombatPlan.None);
        await game.PlayOnAsync(game.Bob, 2, 2);
        Assert.False(teammate.IsTapped);

        game.Script(game.Carol).QueueAttackers(new CombatPlan([new(opponent, game.Alice)]));
        await game.PlayOnAsync(game.Carol, 3, 3);
        Assert.Equal(17, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GraazAndTheNewJuggernautAttackAndWallsCannotBlockEither(int seats)
    {
        var table = Table(seats, new(Battlefield: [Graaz, "Grizzly Bears"]),
            new(Battlefield: ["Wall of Stone", "Hill Giant"]));
        using var game = table.Facade;
        var graaz = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Graaz);
        var changed = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var wall = table.In(table.Bob, ZoneType.Battlefield, "Wall of Stone").InstanceId;
        var giant = table.In(table.Bob, ZoneType.Battlefield, "Hill Giant").InstanceId;
        Assert.True(CurrentCharacteristics.HasSubtype(changed, CardSubtype.Bear));
        Assert.True(CurrentCharacteristics.HasSubtype(changed, CardSubtype.Juggernaut));
        Assert.Equal((5, 3), (changed.GetEffectivePower(), changed.GetEffectiveToughness()));
        Assert.Equal((7, 5), (graaz.GetEffectivePower(), graaz.GetEffectiveToughness()));

        var blocked = false;
        await Play(table, 1, async prompt =>
        {
            if (prompt.AttackOptions is not null)
            {
                Assert.Equal(2, prompt.RequirementsToObey);
                Assert.All(prompt.AttackOptions, o => Assert.True(o.MustAttack));
                await Submit(table, prompt, new DeclareAttackersCommand([new(graaz.InstanceId, table.Bob.Id),
                    new(changed.InstanceId, table.Bob.Id)]));
                return true;
            }
            if (prompt.BlockOptions is null) return false;
            blocked = true;
            var ordinary = Assert.Single(prompt.BlockOptions);
            Assert.Equal(giant, ordinary.BlockerId);
            Assert.Contains(graaz.InstanceId, ordinary.AttackerIds);
            Assert.Contains(changed.InstanceId, ordinary.AttackerIds);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(table, prompt,
                new DeclareBlockersCommand([new(wall, changed.InstanceId)])));
            await Submit(table, prompt, new DeclareBlockersCommand([new(giant, changed.InstanceId)]));
            return true;
        });
        Assert.True(blocked);
        Assert.Equal(13, table.Bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, changed.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GraazReadsTypesFromTheLayersAndOnlyItsOwnAbilityLossStopsTheRequirement(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = Put(game, game.Alice, Graaz);
        var change = Put(game, game.Alice, "Grizzly Bears");
        var effects = game.Services.Effects;
        var strips = TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(change);
        effects.Register(strips);
        Assert.False(CurrentCharacteristics.HasSubtype(change, CardSubtype.Juggernaut));
        Assert.Equal(1, Request(game, game.Alice).RequirementsToObey);
        effects.Unregister(strips);
        Assert.Equal(2, Request(game, game.Alice).RequirementsToObey);

        effects.Register(AbilityEffects.LoseAll(change));
        Assert.Equal(2, Request(game, game.Alice).RequirementsToObey);
        var sourceLosesAbilities = AbilityEffects.LoseAll(source);
        effects.Register(sourceLosesAbilities);
        Assert.Equal(0, Request(game, game.Alice).RequirementsToObey);
        Assert.True(CurrentCharacteristics.HasSubtype(change, CardSubtype.Juggernaut));
        effects.Unregister(sourceLosesAbilities);

        game.Script(game.Alice).QueueAttackers(_ =>
        {
            var request = Request(game, game.Alice);
            Assert.Equal(2, request.RequirementsToObey);
            return request.Repair(CombatPlan.None);
        });
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Equal(8, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndingCombatBeforeAttackersLeavesGraazsRequirementForTheNextCombat(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var graaz = Put(game, game.Alice, Graaz);
        var other = Put(game, game.Alice, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Merciful Mandate", ZoneType.Hand);
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            game.AddMana(game.Alice, "CW");
            return new PriorityAction.CastSpell(spell, []);
        });
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueAttackers(_ =>
        {
            var declaration = Request(game, game.Alice);
            Assert.Equal(2, declaration.RequirementsToObey);
            return declaration.Repair(CombatPlan.None);
        });
        var attacks = game.Record<CreatureAttacksEvent>();
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.Equal([graaz, other], attacks.Select(e => e.Attacker));
        Assert.Equal(8, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GraazIncludesLateCreaturesAndItsDepartureLetsWallsBlockAnExistingAttack(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var graaz = Put(game, game.Alice, Graaz);
        var stolen = Put(game, game.Alice, "Hill Giant");
        var typeLoss = Put(game, game.Alice, "Grizzly Bears");
        var wall = Put(game, game.Bob, "Wall of Stone");
        var late = (Permanent)game.Place(game.Alice, "Raging Goblin", ZoneType.Hand);
        Assert.Equal([graaz, stolen, typeLoss], Request(game, game.Alice).MustAttack);

        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(game.Alice, "R");
            return new PriorityAction.CastSpell(late, []);
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
            game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(typeLoss));
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueAttackers(eligible =>
        {
            Assert.Same(game.Bob, stolen.Controller);
            Assert.False(CurrentCharacteristics.HasSubtype(stolen, CardSubtype.Juggernaut));
            Assert.Equal((3, 3), (stolen.GetEffectivePower(), stolen.GetEffectiveToughness()));
            Assert.False(CurrentCharacteristics.HasSubtype(typeLoss, CardSubtype.Juggernaut));
            Assert.Equal((5, 3), (typeLoss.GetEffectivePower(), typeLoss.GetEffectiveToughness()));
            Assert.Contains(typeLoss, eligible);
            Assert.True(late.HasSummoningSickness);
            Assert.True(CurrentCharacteristics.HasSubtype(late, CardSubtype.Juggernaut));
            Assert.Equal((5, 3), (late.GetEffectivePower(), late.GetEffectiveToughness()));
            Assert.False(BlockLegality.CanBlock(wall, late, out _));
            var request = Request(game, game.Alice);
            Assert.Equal([graaz, late], request.MustAttack);
            return request.Repair(CombatPlan.None);
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Leave(graaz, ZoneType.Exile);
            Assert.True(game.Game.Combat!.IsAttacking(late));
            Assert.False(CurrentCharacteristics.HasSubtype(late, CardSubtype.Juggernaut));
            Assert.Equal((1, 1), (late.GetEffectivePower(), late.GetEffectiveToughness()));
            Assert.Equal(0, Request(game, game.Alice).RequirementsObeyed(late, game.Bob));
            return PriorityAction.Pass;
        });
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(wall, late)]));
        var attacks = game.Record<CreatureAttacksEvent>();
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Equal([graaz, late], attacks.Select(e => e.Attacker));
        var block = Assert.Single(blocks);
        Assert.Same(wall, block.Blocker);
        Assert.Same(late, block.BlockedAttacker);
        Assert.False(typeLoss.IsTapped);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BloodshedFeverRequiresOnlyTheCreatureItCurrentlyEnchants(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var first = Put(game, game.Alice, "Grizzly Bears");
        var second = Put(game, game.Alice, "Hill Giant");
        game.SetTurn(game.Bob);
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Bob, "Bloodshed Fever", "R", first);
        await game.ResolveAsync();
        Assert.Same(first, aura.AttachedTo);
        Assert.Equal([first], Request(game, game.Alice).MustAttack);

        aura.AttachTo(second);
        Assert.Equal([second], Request(game, game.Alice).MustAttack);
        game.Script(game.Alice).QueueAttackers(Request(game, game.Alice).Repair(CombatPlan.None));
        await game.PlayOnAsync(game.Alice, 2, 2);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.False(first.IsTapped);
        Assert.True(second.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ExpectsContainedFault]
    public async Task EachReleasedCardPassesStrictAdmissionAndAllPrintedLinesPlay(int seats)
    {
        string[] names = ["Angler Turtle", "Bloodshed Fever", Graaz];
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: names), playersGame: true);
        Assert.All(game.Alice.Zones.Library.GetCards(), c => Assert.True(CardImplementation.IsPlayable(c, out var why), why));
        foreach (var name in names)
        {
            if (seats == 4)
            {
                await WholeCardGame.PlayAtFourSeats(name);
                continue;
            }
            var played = await WholeCardGame.Play(name);
            Assert.True(played.ByFamily + played.ByOwnTest >= 2, name);
        }
    }
}
