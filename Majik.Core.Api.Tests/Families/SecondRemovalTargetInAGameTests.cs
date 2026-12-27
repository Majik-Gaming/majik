using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SecondRemovalTargetInAGameTests
{
    internal const string Dust = "Return to Dust";
    internal const string Crush = "Relic Crush";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSecondTargetCanBeAnnouncedOffMain(int seats)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Dust)!;
        var family = new InstructionSpellFamily();
        Assert.NotNull(family.Read(row, row.OracleText!));

        using var game = Table(seats);
        game.SetTurn(game.Alice, StepStateType.End);
        var first = game.Place(game.Bob, "Bident of Thassa");
        var second = game.Place(game.Bob, "Mind Stone");
        var spell = game.Place(game.Alice, Dust, ZoneType.Hand);
        game.AddMana(game.Alice, "WWCC");
        game.Script(game.Alice).QueueTargets([first]);
        game.Script(game.Alice).QueueTargets([second]);

        Assert.True(await game.CastAsync(game.Alice, spell));
        var prompt = game.Script(game.Alice).TargetRequestsSeen[1];
        Assert.Equal(0, prompt.MinTargets);
        Assert.Equal(1, prompt.MaxTargets);
        Assert.DoesNotContain(first, prompt.LegalCandidates);
        Assert.Contains("won't be exiled", prompt.Description, StringComparison.Ordinal);
        game.SetTurn(game.Alice);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
    }

    internal static TestGame Table(int seats) => seats == 2 ? new TestGame() : PerOpponentRemovalInAGameTests.Seats();
}
