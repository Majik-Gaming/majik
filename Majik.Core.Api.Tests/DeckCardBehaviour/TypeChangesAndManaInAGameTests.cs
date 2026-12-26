using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class TypeChangesAndManaInAGameTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AResolvedTypeChangeLeavesBothUntappedForestsPayable(bool aura, bool manual)
    {
        const string bears = "Grizzly Bears";
        const string touch = "Tezzeret's Touch";
        const string werewolf = "Werewolf Pack Leader";
        var table = aura
            ? LiveTable.Create(new Seat(Hand: [touch, bears], Battlefield: ["Island", "Swamp", "Wastes", "Forest", "Forest"]),
                new Seat(Battlefield: ["Ornithopter"]))
            : LiveTable.Create(new Seat(Hand: [bears], Battlefield: [werewolf, .. Enumerable.Repeat("Forest", 6)]), new Seat());
        using var game = table.Facade;
        var creature = table.In(table.Alice, ZoneType.Hand, bears);
        var preliminary = aura ? table.In(table.Alice, ZoneType.Hand, touch) : table.In(table.Alice, ZoneType.Battlefield, werewolf);
        var changed = (Permanent)(aura ? table.In(table.Bob, ZoneType.Battlefield, "Ornithopter") : preliminary);
        if (aura) table.PreferTargets.Add(changed.InstanceId);
        var firstSources = table.Alice.Zones.Battlefield.CardsView.Where(c => c.Name is "Island" or "Swamp" or "Wastes")
            .Select(c => c.InstanceId).ToArray();
        Guid[] remaining = [];
        ManaPaymentViewDto? offer = null;
        table.ManaAnswer = prompt =>
        {
            if (prompt.ManaPayment?.SourceCardId == preliminary.InstanceId && aura) return new ChooseManaCommand(firstSources);
            if (prompt.ManaPayment?.SourceCardId != creature.InstanceId) return null;
            offer = prompt.ManaPayment;
            return manual ? new ChooseManaCommand(remaining) : null;
        };

        await table.RunAsync(table.InMain(
            () => aura ? LiveTable.Cast(preliminary) : new ActivateAbilityCommand(preliminary.InstanceId,
                Assert.Single(preliminary.Abilities.OfType<ActivatedAbility>()).Id),
            () =>
            {
                Assert.True(CurrentCharacteristics.IsCreatureOnBattlefield(changed));
                if (!aura) Assert.False(CurrentCharacteristics.HasSubtype(changed, CardSubtype.Human));
                remaining = table.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
                    .Where(c => c.Name == "Forest" && !c.IsTapped).Select(c => c.InstanceId).ToArray();
                Assert.Equal(2, remaining.Length);
                return LiveTable.Cast(creature);
            }), maxTurns: 1);

        Assert.NotNull(offer);
        Assert.True(offer.AutoPayAvailable);
        Assert.NotNull(offer.Proposal);
        Assert.Equal(remaining.Order(), offer.PayableSources!.Select(s => s.PermanentId).Order());
        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
    }
}
