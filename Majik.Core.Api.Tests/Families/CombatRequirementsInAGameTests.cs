using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CombatRequirementsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SirenRequiresAttackingThePlayer(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var siren = game.Place(game.Alice, (Permanent)Build("Alluring Siren", game.Alice));
        siren.ClearSummoningSickness();
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        var walker = game.Place(game.Alice, new Planeswalker("Walker", "{1}", 3));
        game.SetTurn(game.Bob);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(siren.Abilities.OfType<IActivatedAbility>()), attacker));
        await game.ResolveAsync();
        var request = AttackEachCombatInAGameTests.Request(game, game.Bob);
        AttackEachCombatInAGameTests.Required(request, attacker, game.Alice);
        Assert.NotNull(request.Check(new CombatPlan([new(attacker, walker)])));
        Assert.Equal(0, request.RequirementsObeyed(attacker, walker));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HuntDownRequiresOnlyTheNamedLegalPair(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, Build("Hunt Down", game.Alice), ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueTargets([blocker]);
        game.Script(game.Alice).QueueTargets([attacker]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        await game.ResolveAsync();

        var request = new BlockRequest(game.Bob, [attacker, second], [blocker], game.Services.Effects,
            game.Services.AttackRestrictions);
        Assert.Equal(1, request.RequirementsToObey);
        Assert.NotNull(request.Check(BlockPlan.None));
        Assert.NotNull(request.Check(new BlockPlan([new(blocker, second)])));
        Assert.Equal(new BlockerDeclaration(blocker, attacker), Assert.Single(request.Repair(BlockPlan.None).Blockers));

        blocker.Tap();
        request = new BlockRequest(game.Bob, [attacker, second], [blocker], game.Services.Effects,
            game.Services.AttackRestrictions);
        Assert.Null(request.Check(BlockPlan.None));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CompetingPairAndLureRequirementsUseOneMaximum(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var first = DeclarationWitness.Place(game, game.Alice);
        var second = DeclarationWitness.Place(game, game.Alice);
        var required = DeclarationWitness.Place(game, game.Bob);
        var spare = DeclarationWitness.Place(game, game.Bob);
        game.SetTurn(game.Alice);
        await Cast("Alluring Scent", [first]);
        await Cast("Alluring Scent", [second]);
        await Cast("Hunt Down", [required, first]);

        var offer = new BlockRequest(game.Bob, [first, second], [required, spare], game.Services.Effects,
            game.Services.AttackRestrictions);
        Assert.Equal(3, offer.RequirementsToObey);
        Assert.NotNull(offer.Check(new BlockPlan([new(required, second), new(spare, first)])));
        Assert.Null(offer.Check(new BlockPlan([new(required, first), new(spare, second)])));
        var sameAttacker = new BlockPlan([new(required, first), new(spare, first)]);
        Assert.Null(offer.Check(sameAttacker));
        Assert.Equal(sameAttacker.Blockers, offer.Repair(sameAttacker).Blockers);

        async Task Cast(string name, Permanent[] targets)
        {
            var spell = game.Place(game.Alice, Build(name, game.Alice), ZoneType.Hand);
            game.AddMana(game.Alice, name == "Hunt Down" ? "G" : "CGG");
            Assert.True(await game.CastAsync(game.Alice, spell, targets));
            await game.ResolveAsync();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DiplomatsReachArrivalsUntilCleanup(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var diplomats = (Permanent)game.Place(game.Alice, Build("Goblin Diplomats", game.Alice));
        diplomats.ClearSummoningSickness();
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(diplomats.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        game.Leave(diplomats, ZoneType.Graveyard);
        var arrival = (Permanent)game.Place(game.Bob, "Raging Goblin");
        var request = AttackEachCombatInAGameTests.Request(game, game.Bob);
        AttackEachCombatInAGameTests.Required(request, arrival, game.Alice);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(arrival, game.Alice)]));
        await game.RunTurnAsync(game.Bob, game.Context(game.Bob).TurnNumber);
        arrival.Untap();
        Assert.Equal(0, AttackEachCombatInAGameTests.Request(game, game.Bob).RequirementsObeyed(arrival, game.Alice));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void PiperRequiresFlyingButDoesNotGivePermissionToBlock(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var piper = (Permanent)game.Place(game.Alice, Build("Talruum Piper", game.Alice));
        var flyer = (Permanent)game.Place(game.Bob, "Serra Angel");
        var reach = (Permanent)game.Place(game.Bob, "Giant Spider");
        var request = Offer();
        Assert.Equal(new BlockerDeclaration(flyer, piper), Assert.Single(request.Default.Blockers));
        Assert.Null(request.Check(new BlockPlan([new(flyer, piper), new(reach, piper)])));
        flyer.Tap();
        Assert.Null(Offer().Check(BlockPlan.None));
        flyer.Untap();

        game.Services.Effects.Register(AbilityEffects.LoseAll(piper));
        Assert.Null(Offer().Check(BlockPlan.None));

        BlockRequest Offer() => new(game.Bob, [piper], [flyer, reach], game.Services.Effects,
            game.Services.AttackRestrictions);
    }

    [Theory]
    [InlineData(2, false), InlineData(2, true), InlineData(4, false), InlineData(4, true)]
    public async Task AttackTriggerOffersOnlyThePlaneswalkerDefendersCreatures(int seats, bool choose)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var foe = game.Players[^1];
        var attacker = (Permanent)game.Place(game.Alice, Build("Impetuous Devils", game.Alice));
        var walker = game.Place(foe, new Planeswalker("Walker", "{1}", 3));
        var blocker = DeclarationWitness.Place(game, foe);
        var other = DeclarationWitness.Place(game, game.Alice);
        if (seats > 2) DeclarationWitness.Place(game, game.Bob);
        game.SetTurn(game.Alice);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(attacker, walker)]));
        script.QueueTargets(choose ? [blocker] : []);
        if (choose) game.Script(foe).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ => PriorityAction.Pass);
        var checkedRequirement = false;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var target = Assert.Single(script.TargetRequestsSeen);
            Assert.Same(blocker, Assert.Single(target.LegalCandidates));
            Assert.Equal(choose ? 1 : 0, DeclarationWitness.Blocks(game, blocker, attacker));
            Assert.Equal(0, DeclarationWitness.Blocks(game, other, attacker));
            checkedRequirement = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);
        Assert.True(checkedRequirement);
    }

    [Theory]
    [InlineData(false, 2), InlineData(true, 2), InlineData(false, 4), InlineData(true, 4)]
    public async Task BotUsesSirenOnlyWhenTheOpponentCanBeDrawnIntoAGoodBlock(bool client, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var siren = (Permanent)game.Place(game.Alice, Build("Alluring Siren", game.Alice));
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        siren.ClearSummoningSickness();
        attacker.ClearSummoningSickness();
        game.SetTurn(game.Bob, StepStateType.BeginningOfCombat);
        IPlayerAgent agent = client ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        Assert.IsType<PriorityAction.PassAction>(await agent.ChoosePriorityActionAsync(game.Context(game.Alice)));
        game.Place(game.Alice, "Hill Giant");
        var activation = Assert.IsType<PriorityAction.ActivateAbility>(
            await agent.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(siren, activation.Ability.Source);
        game.SetAgent(game.Alice, agent);
        Assert.True(await game.ActAsync(game.Alice, activation));
        await game.ResolveAsync();
        AttackEachCombatInAGameTests.Required(AttackEachCombatInAGameTests.Request(game, game.Bob), attacker, game.Alice);
    }

    private static ICard Build(string name, Majik.Core.Players.Player owner)
    {
        var read = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(read.Card is not null, string.Join("; ", read.Refusals));
        return DefinitionBuild.Build(read.Card.Definition, owner);
    }
}
