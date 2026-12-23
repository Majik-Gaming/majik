using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>Paying a simple activation whose sacrifice may also make its mana asks a payment search that does not grow with
/// the permanents on the board.</summary>
public sealed class SimpleActivationSearchBoundTests
{
    private const int Bound = 40_000;

    [Theory]
    [InlineData("Cephalid Scout", "Island", 8, 0)]
    [InlineData("Cephalid Scout", "Island", 20, 5)]
    [InlineData("Akki Scrapchomper", "Mountain", 8, 3)]
    [InlineData("Akki Scrapchomper", "Mountain", 12, 5)]
    [InlineData("Akki Scrapchomper", "Mountain", 20, 5)]
    public async Task ALandOrArtifactSacrificeWithManaStaysWithinTheBound(string name, string land, int lands, int treasures)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        for (var i = 0; i < lands; i++) game.Place(game.Alice, land);
        using (game.Game.EnterScope())
            for (var i = 0; i < treasures; i++) TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);

        ManaPaymentResolver.ResetSearchStates();
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();

        ManaPaymentResolver.LastSearchStates.Should().BeLessThan(Bound);
    }

    [Fact]
    public async Task AHundredCreaturesBesidePhyrexianVaultAskNoMoreOfTheSearch()
    {
        async Task<int> States(int creatures)
        {
            using var game = new TestGame();
            var vault = (Permanent)game.Place(game.Alice, "Phyrexian Vault");
            for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
            for (var i = 0; i < creatures; i++) game.Place(game.Alice, "Grizzly Bears");
            ManaPaymentResolver.ResetSearchStates();
            (await game.ActivateAsync(game.Alice, vault.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
            return ManaPaymentResolver.LastSearchStates;
        }

        var few = await States(10);
        (await States(100)).Should().Be(few).And.BeLessThan(Bound);
    }
}
