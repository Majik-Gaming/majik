using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 102.2, 109.5, 610.3: both opponents supply legal targets and only the chosen object is held.</summary>
public sealed class SourceBoundExileThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Alabaster Host Intercessor", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Angel of Sanctions", 2, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Annex Sentry", 2, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Banisher Priest", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Citizen's Arrest", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Constricting Sliver", 1, OpponentWordings.AnOpponent, false, true)]
    [ThreeSeatCase("Detention Chariot", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Dusk Rose Reliquary", 3, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Earth Kingdom Jailer", 1, OpponentWordings.AnOpponent, true, false)]
    [ThreeSeatCase("Fairgrounds Warden", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Faith Unbroken", 2, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Food Coma", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Henchbots", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Hieromancer's Cage", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Isolation Zone", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Liminal Hold", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Makeshift Binding", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Malfunctioning Holodeck", 2, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Memory Trap", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Prayer of Binding", 2, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Prison Realm", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Seal from Existence", 2, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Seam Rip", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Silkwrap", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Stasis Snare", 2, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Static Net", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Stormplain Detainment", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Super Villain Lockup", 2, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Thopter Arrest", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Trapped in the Screen", 2, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Vault Guardsman", 2, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("Web Up", 1, OpponentWordings.AnOpponent, false, false)]
    [ThreeSeatCase("White Auracite", 1, OpponentWordings.AnOpponent, false, false)]
    public async Task TheThirdSeatIsAnOpponentAndGetsItsCardBack(string name, bool expensive, bool granted)
    {
        using var game = new TestGame(carol: new());
        var targetName = expensive ? "Craw Wurm" : "Grizzly Bears";
        var (ours, secondSeat, thirdSeat) = (
            (Permanent)game.Place(game.Alice, targetName),
            (Permanent)game.Place(game.Bob, targetName),
            (Permanent)game.Place(game.Carol, targetName));
        foreach (var card in new[] { ours, secondSeat, thirdSeat }) card.Tap();

        var granter = granted ? game.Place(game.Alice, name) : null;
        game.Script(game.Alice).QueueTargets([thirdSeat]);
        game.Script(game.Alice).QueueYesNo(true);
        var source = await game.EnterAsync(game.Alice, granted ? "Universal Automaton" : name);
        await game.ResolveAsync();

        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Contains(secondSeat, request.LegalCandidates);
        Assert.Contains(thirdSeat, request.LegalCandidates);
        Assert.DoesNotContain(ours, request.LegalCandidates);
        Assert.Equal(ZoneType.Exile, thirdSeat.Zone);
        Assert.Equal(ZoneType.Battlefield, secondSeat.Zone);
        Assert.Equal(ZoneType.Battlefield, ours.Zone);
        if (granter is not null)
        {
            game.Leave(granter, ZoneType.Graveyard);
            Assert.Equal(ZoneType.Exile, thirdSeat.Zone);
        }

        game.Leave(source, ZoneType.Hand);
        Assert.Equal(ZoneType.Battlefield, thirdSeat.Zone);
        Assert.Same(game.Carol, thirdSeat.Controller);
    }

    [Fact]
    [ThreeSeatProof("Consulate Crackdown", 1, OpponentWordings.AnOpponent)]
    public async Task AGroupCanHoldArtifactsFromBothOpponents()
    {
        using var game = new TestGame(carol: new());
        var ours = game.Place(game.Alice, "Sol Ring");
        var secondSeat = game.Place(game.Bob, "Sol Ring");
        var thirdSeat = game.Place(game.Carol, "Sol Ring");
        var source = game.Enter(game.Alice, "Consulate Crackdown");

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, ours.Zone);
        Assert.Equal(ZoneType.Exile, secondSeat.Zone);
        Assert.Equal(ZoneType.Exile, thirdSeat.Zone);
        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Battlefield, secondSeat.Zone);
        Assert.Equal(ZoneType.Battlefield, thirdSeat.Zone);
    }

    [Fact]
    [ThreeSeatProof("Colossal Whale", 2, OpponentWordings.DefendingPlayer)]
    public async Task TheOptionalAttackExileTargetsTheThirdSeatWhenItDefends()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), carol: new());
        var whale = (Permanent)game.Place(game.Alice, "Colossal Whale");
        var second = game.Place(game.Bob, "Grizzly Bears");
        var third = game.Place(game.Carol, "Grizzly Bears");
        whale.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(whale, game.Carol)]));
        game.Script(game.Alice).QueueTargets([third]);
        game.Script(game.Alice).QueueYesNo(true);

        await game.RunTurnAsync(game.Alice);

        var offer = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Same(third, Assert.Single(offer.LegalCandidates));
        Assert.Equal(ZoneType.Battlefield, second.Zone);
        Assert.Equal(ZoneType.Exile, third.Zone);
        game.Leave(whale, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Battlefield, third.Zone);
        Assert.Same(game.Carol, third.Controller);
    }
}
