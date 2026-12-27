using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using FamilyTable = Majik.Core.Api.Tests.NodePilot.Table;
using WholeCardGames = Majik.Core.Api.Tests.WholeCards.WholeCards;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TreasureExileInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayCard);

    public static TheoryData<LineReading> Readings() => new()
    {
        Reading("that card"), Reading("it"),
    };

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline)]
    public async Task OnlyTheTreasureCostAndSameTurnPlayRoundTrip(LineReading reading)
    {
        var family = new TreasureExileActivationFamily();
        var text = Assert.IsType<string>(family.TryRender(reading));
        var fixture = new CardEntity { Name = "Fixture", TypeLine = "Artifact", OracleText = text };
        Assert.Equal(reading, family.Read(fixture, text));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), fixture));
        var proof = ProofRunner.For(new TreasureExileActivationProof());
        await proof.Baseline(reading);
        foreach (var mutant in proof.Mutations(reading).Cast<LineReading>())
            Assert.True(await proof.Kills(reading, mutant), mutant.Parameters);
    }

    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [InlineData(FaceBreaker, 2)]
    [InlineData(FaceBreaker, 4)]
    [InlineData(Heroes, 2)]
    [InlineData(Heroes, 4)]
    public async Task CompleteCardsAreAdmittedAndPlayTheirPrintedLines(string name, int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, seats));
        if (seats == 4)
            await WholeCardGames.PlayAtFourSeats(name);
        else
            await WholeCardGames.Play(name);
    }

    private static LineReading Reading(string wording) => new(TreasureExileActivationFamily.FamilyName,
        $";Sacrifice a Treasure: Exile the top card of your library. You may play {wording} this turn.");

    private static async Task PlayCard(string name)
    {
        using var game = Table(2, ["Forest", "Forest", "Forest"]);
        FamilyTable.Count();
        var player = game.Alice;
        var source = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, source.ManaCost!);
        Assert.True(await game.CastAsync(player, source));
        await game.ResolveAsync();
        if (!player.Zones.Battlefield.CardsView.Any(c => c.Name == "Treasure Token"))
        {
            game.Script(player).QueueAttackers(new CombatPlan([new(Attacker(game, "Grizzly Bears"), game.Bob)]));
            await game.RunTurnAsync(player);
            game.SetTurn(player, turn: 3);
        }
        var treasures = player.Zones.Battlefield.CardsView.Count(c => c.Name == "Treasure Token");
        Assert.True(treasures > 0);
        Assert.True(await Activate(game, source));
        await game.ResolveAsync();
        var land = Assert.Single(player.Zones.Exile.CardsView);
        Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(land)));
        Assert.Equal(treasures - 1, player.Zones.Battlefield.CardsView.Count(c => c.Name == "Treasure Token"));
    }
}
