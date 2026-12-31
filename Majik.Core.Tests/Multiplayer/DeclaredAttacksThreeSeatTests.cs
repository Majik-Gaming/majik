using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class DeclaredAttacksThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Curse of Vitality", 2, OpponentWordings.EachOpponent, false)]
    [ThreeSeatCase("Curse of Verbosity", 2, OpponentWordings.EachOpponent, true)]
    public async Task CurseRewardsTheThirdSeatAndTheAuraController(string name, bool draws)
    {
        using var game = Table();
        var aura = (Permanent)game.Enter(game.Alice, name);
        aura.AttachAura(game.Bob);
        await Attack(game, game.Carol, game.Bob, 2);
        Assert.Equal(draws ? 1 : 0, game.Alice.Zones.Hand.Count);
        Assert.Equal(draws ? 2 : 1, game.Carol.Zones.Hand.Count);
        Assert.Equal(draws ? 20 : 22, game.Alice.LifeTotal);
        Assert.Equal(draws ? 20 : 22, game.Carol.LifeTotal);
        Assert.Empty(game.Bob.Zones.Hand.CardsView);
        Assert.Equal(16, game.Bob.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Everett K. Ross, Hapless Attaché", 2, OpponentWordings.AnOpponent)]
    public async Task EverettSeesTheThirdSeatAttackWithTwoCreatures()
    {
        using var game = Table();
        game.Place(game.Alice, "Everett K. Ross, Hapless Attaché");
        await Attack(game, game.Carol, game.Alice, 2);
        Assert.Single(game.Alice.Zones.Hand.CardsView);
        Assert.Empty(game.Bob.Zones.Hand.CardsView);
    }

    [Fact]
    [ThreeSeatProof("Oath of Kaya", 2, OpponentWordings.AnOpponent)]
    public async Task OathHurtsTheThirdSeatForAttackingThePlaneswalker()
    {
        using var game = Table();
        game.Place(game.Alice, "Oath of Kaya");
        var walker = game.Place(game.Alice,
            (Permanent)DefinitionBuild.Build(CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), game.Alice));
        await Attack(game, game.Carol, walker, 2);
        Assert.Equal(22, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("HYDRA Infiltration", 1, OpponentWordings.TargetOpponent)]
    [ThreeSeatProof("HYDRA Infiltration", 2, OpponentWordings.TargetOpponent)]
    public async Task HydraCanTargetTheThirdSeatOnEntryAndOnAttack()
    {
        using var game = Table();
        game.Place(game.Bob, "Island", ZoneType.Hand);
        for (var i = 0; i < 2; i++) game.Place(game.Carol, "Island", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        game.Enter(game.Alice, "HYDRA Infiltration");
        await game.ResolveAsync();
        Assert.Single(game.Bob.Zones.Hand.CardsView);
        Assert.Empty(game.Carol.Zones.Hand.CardsView);

        await Attack(game, game.Alice, game.Bob, 1);
        Assert.Equal(21, game.Alice.LifeTotal);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(19, game.Carol.LifeTotal);
        var requests = game.Script(game.Alice).TargetRequestsSeen;
        Assert.Equal(2, requests.Count);
        Assert.All(requests, request =>
        {
            Assert.Equal(2, request.LegalCandidates.Count);
            Assert.Contains(game.Bob, request.LegalCandidates);
            Assert.Contains(game.Carol, request.LegalCandidates);
        });
    }

    [Fact]
    [ThreeSeatProof("Reaper's Talisman", 2, OpponentWordings.DefendingPlayer)]
    public async Task TalismanDrainsTheThirdSeatWhenItsPlaneswalkerIsAttacked()
    {
        using var game = Table();
        var walker = game.Place(game.Carol,
            (Permanent)DefinitionBuild.Build(CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), game.Carol));
        var blade = (Permanent)game.Place(game.Alice, "Reaper's Talisman");
        await Attack(game, game.Alice, walker, 1, blade);
        Assert.Equal(22, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
    }

    private static TestGame Table()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 10)]);
        return new TestGame(seat, seat, seat);
    }

    private static Task Attack(TestGame game, Player actor, object target, int count, Permanent? equipment = null)
    {
        var attacks = Enumerable.Range(0, count).Select(_ =>
        {
            var creature = (Permanent)game.Place(actor, "Grizzly Bears");
            creature.ClearSummoningSickness();
            equipment?.AttachTo(creature);
            return new AttackerDeclaration(creature, target);
        }).ToArray();
        game.Script(actor).QueueAttackers(new CombatPlan(attacks));
        return game.RunTurnAsync(actor);
    }
}
