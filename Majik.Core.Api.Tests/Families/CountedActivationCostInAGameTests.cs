using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedActivationCostInAGameTests(ITestOutputHelper output)
{
    private const string Logbook = "Tamiyo's Logbook";

    [Fact]
    public async Task ThreeOtherArtifactsMakeTheLogbookDrawForTwoAndBlue()
    {
        var table = LiveTable.Create(
            new Seat(Battlefield: [Logbook, "Ornithopter", "Ornithopter", "Ornithopter", "Wastes", "Wastes", "Island"]),
            new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Logbook);
        var receipts = new List<CostsPaidEvent>();
        facade.EventBus.Subscribe<CostsPaidEvent>(receipts.Add);
        var sent = false;
        var handBefore = 0;
        var drew = false;
        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || !table.IsMain || table.StackCount != 0) return null;
            if (sent)
            {
                drew |= table.Alice.Zones.Hand.GetCards().Count() == handBefore + 1;
                return null;
            }

            var offer = Assert.Single(prompt.LegalActions!.ActivatableAbilities, option =>
                option.PermanentInstanceId == source.InstanceId && option.Kind == "Activated");
            handBefore = table.Alice.Zones.Hand.GetCards().Count();
            sent = true;
            return new ActivateAbilityCommand(source.InstanceId, offer.AbilityId);
        });

        Assert.Empty(table.Problems);
        Assert.True(sent);
        Assert.True(drew);
        Assert.True(source.IsTapped);
        Assert.Contains(table.Prompts, p => p.ManaPayment is { TotalCost: "{2}{U}" } payment
            && payment.SourceCardId == source.InstanceId);
        Assert.Equal("{2}{U}", Assert.Single(Assert.Single(receipts).Costs.OfType<ManaCostCost>()).Cost.ToBraceString());
    }
}
