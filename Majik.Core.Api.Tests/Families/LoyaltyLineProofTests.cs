using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of <see cref="LoyaltyLineFamily"/>, each a real game: the baseline plays every reading the pool
/// prints, and the other scenarios sweep the per-card game of every claimed card.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class LoyaltyLineProofTests(ITestOutputHelper output)
{
    private const string F = "line." + LoyaltyLineFamily.FamilyName;

    private static LoyaltyLineProof Proof() => new();

    public static TheoryData<string, string?> Readings()
    {
        var data = new TheoryData<string, string?>();
        foreach (var reading in Proof().PoolReadings) data.Add(reading.Parameters, reading.Self);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline)]
    public Task Baseline_EveryReadingPaysItsLoyaltyAndDoesWhatItSays(string parameters, string? self) =>
        ProofRunner.For(Proof()).Baseline(new LineReading(LoyaltyLineFamily.FamilyName, parameters, Self: self));

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange)]
    public Task ControlChange_EveryCard_ItsControllerGetsTheToken() =>
        Proof().Sweep("", Variant.ControlChange, LoyaltyLineGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats)]
    public Task ThreeSeats_EveryCard_OnlyItsControllerGetsTheToken() =>
        Proof().Sweep("", Variant.ThreeSeats, LoyaltyLineGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.Copy)]
    public Task Copy_EveryCard_ATokenCopyActivatesItsOwnAbility() =>
        Proof().Sweep("", Variant.Copy, LoyaltyLineGame.Plays, output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation)]
    public Task LastKnownInformation_EveryCard_TheAbilityOutlivesItsWalker() =>
        Proof().Sweep("", Variant.Plain, LoyaltyLineGame.LeavesWithItsAbilityOnTheStack, output);

    // CR 614.16: the token is doubled. The loyalty cost is no effect, so what is paid is not.
    [Theory]
    [InlineData("Arlinn, Voice of the Pack")]
    [ProvesFamily(F, Scenario.Replacement)]
    public async Task Replacement_DoublingSeasonDoublesTheTokenAndNotTheCost(string name)
    {
        var node = LoyaltyLineGame.Read(name);
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var walker = (Majik.Core.Cards.Permanent)await game.EnterAsync(game.Alice, name);
        game.SetTurn(game.Alice);
        var loyalty = walker.GetEffectiveLoyalty()!.Value;

        Assert.True(await LoyaltyLineGame.Activate(game, game.Alice, walker, node));
        Assert.Equal(loyalty + node.Change, walker.GetEffectiveLoyalty());
        await game.ResolveAsync();

        var tokens = LoyaltyLineGame.Tokens(game.Alice, node);
        Assert.Equal(2, tokens.Count);
        foreach (var token in tokens) LoyaltyLineGame.IsPrintedToken(token, node);
    }
}
