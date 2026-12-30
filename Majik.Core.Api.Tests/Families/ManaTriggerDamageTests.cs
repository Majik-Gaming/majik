using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Payments;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ManaTriggerDamageTests
{
    // CR 605.4a, 119.4. The same hit is part of the mana ability when planning and when paying.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task AutomaticPaymentBudgetsTheWholeHit(int life)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        payer.AutoPayKeepsLastLife = payer.NeverPaysLastLifeForMana = true;
        payer.SetLifeTotal(life);
        const string line = "Whenever a player taps a land for mana, that player adds one mana of any type that land produced, and this enchantment deals 2 damage to the player.";
        var card = new CardEntity { Name = "Source", TypeLine = "Enchantment", OracleText = line };
        var family = new TappedForManaFamily();
        var reading = family.Read(card, line)!;
        var definition = CardDefinition.Enchantment("Source", "{0}").WithAbility(family.Define(reading)!.Value.Single()).Build();
        game.Place(game.Bob, DefinitionBuild.Build(definition, game.Bob));
        var land = (Permanent)game.Place(payer, "Forest");
        var request = TestPayments.Request(payer, "GG");

        var plan = request.Proposal;
        Assert.Equal(life > 2, plan is not null);
        Assert.False(land.IsTapped);
        Assert.Equal(life, payer.LifeTotal);
        if (plan is null) return;
        Assert.True((await Payment.ExecuteAsync(request.Cost, plan, request.Context, game.Context())).Paid);
        Assert.Equal(1, payer.LifeTotal);
    }
}
