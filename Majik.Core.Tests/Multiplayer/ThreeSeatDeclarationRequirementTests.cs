using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatDeclarationRequirementTests
{
    [Theory]
    [ThreeSeatCase("Alluring Siren", 1, OpponentWordings.AnOpponent, "")]
    [ThreeSeatCase("Shipwreck Singer", 2, OpponentWordings.AnOpponent, "CU")]
    public async Task SirenOffersBothOpponentsAndRequiresOnlyTheChosenCreatureToAttack(string name, string mana)
    {
        using var game = new TestGame(carol: new());
        var siren = (Permanent)game.Place(game.Alice, name);
        var own = ReadyBear(game, game.Alice);
        var other = ReadyBear(game, game.Bob);
        var chosen = ReadyBear(game, game.Carol);
        siren.ClearSummoningSickness();
        game.SetTurn(game.Carol);

        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        Assert.True(await game.ActivateAsync(game.Alice, siren.Abilities.OfType<IActivatedAbility>().First(), chosen));
        await game.ResolveAsync();
        var targets = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(other, targets);
        Assert.Contains(chosen, targets);
        Assert.DoesNotContain(own, targets);
        Assert.Equal(1, AttackOffer(game, game.Carol).RequirementsObeyed(chosen, game.Alice));
        Assert.Equal(name == "Shipwreck Singer" ? 1 : 0,
            AttackOffer(game, game.Carol).RequirementsObeyed(chosen, game.Bob));
        Assert.Equal(0, AttackOffer(game, game.Bob).RequirementsObeyed(other, game.Alice));
    }

    [Fact]
    [ThreeSeatProof("Bident of Thassa", 2, OpponentWordings.AnOpponent)]
    public async Task BidentRequiresBothOpponentsCreaturesToAttack()
    {
        using var game = new TestGame(carol: new());
        var bident = game.Place(game.Alice, "Bident of Thassa");
        var own = ReadyBear(game, game.Alice);
        var first = ReadyBear(game, game.Bob);
        var second = ReadyBear(game, game.Carol);
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "UU");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(bident.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(0, AttackOffer(game, game.Alice).RequirementsObeyed(own, game.Bob));
        Assert.Equal(1, AttackOffer(game, game.Bob).RequirementsObeyed(first, game.Carol));
        Assert.Equal(1, AttackOffer(game, game.Carol).RequirementsObeyed(second, game.Bob));
    }

    [Fact]
    [ThreeSeatProof("Impetuous Devils", 2, OpponentWordings.DefendingPlayer)]
    public async Task DevilsCanChooseAThirdSeatBlockerWhenAttackingItsPlaneswalker()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Mountain", ZoneType.Library);
        var attacker = (Permanent)game.Place(game.Alice, "Impetuous Devils");
        var walker = game.Place(game.Carol, new Planeswalker("Walker", "{1}", 3));
        var first = ReadyBear(game, game.Bob);
        var chosen = ReadyBear(game, game.Carol);
        var other = ReadyBear(game, game.Carol);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(attacker, walker)]));
        script.QueueTargets([chosen]);
        game.Script(game.Carol).QueueBlockers(new BlockPlan([new(chosen, attacker)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ => PriorityAction.Pass);
        var observed = false;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var targets = Assert.Single(script.TargetRequestsSeen).LegalCandidates;
            Assert.Contains(chosen, targets);
            Assert.Contains(other, targets);
            Assert.DoesNotContain(first, targets);
            var offer = new BlockRequest(game.Carol, [attacker], [chosen, other], game.Services.Effects,
                game.Services.AttackRestrictions);
            Assert.Equal(new BlockerDeclaration(chosen, attacker), Assert.Single(offer.Default.Blockers));
            observed = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);
        Assert.True(observed);
    }

    private static Permanent ReadyBear(TestGame game, Player owner)
    {
        var creature = (Permanent)game.Place(owner, "Grizzly Bears");
        creature.ClearSummoningSickness();
        return creature;
    }

    private static AttackRequest AttackOffer(TestGame game, Player attacker) => new(attacker,
        CombatDeclarationRules.EligibleAttackers(attacker, game.Players, game.Services.Effects), game.Players,
        game.Services.Effects, game.Services.AttackRestrictions);
}
