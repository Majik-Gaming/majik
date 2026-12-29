using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeRecipientGames
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SkystreamersHelperCanPayWhileAnotherSeatGetsTheGain(int seats)
    {
        const string name = "Skystreamer";
        var caster = new Seat(Hand: [name], Battlefield: ["Plains"]);
        var helper = new Seat(Battlefield: ["Boon Reflection", "Wastes", "Wastes", "Wastes", "Wastes"]);
        var other = new Seat(Battlefield: ["Boon Reflection"]);
        var table = seats == 2 ? LiveTable.Create(caster, helper) : LiveTable.Create(caster, helper, other, new Seat());
        using var facade = table.Facade;
        var recipient = facade.Seats[seats == 2 ? 1 : 2];
        var card = (Permanent)table.In(table.Alice, ZoneType.Hand, name);
        table.XAnswer = 4;
        table.ChoiceAnswer = prompt => prompt.Label?.StartsWith("Assist: choose", StringComparison.Ordinal) == true
            ? new ChoiceCommand(prompt.ChoiceView!.Kind, [table.Bob.Id])
            : null;
        table.TargetAnswer = _ => new ChooseTargetsCommand([recipient.Id]);
        var changes = new List<LifeChangedEvent>();
        facade.EventBus.Subscribe<LifeChangedEvent>(changes.Add);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)));

        Assert.Empty(table.Problems);
        Assert.True(card.IsPresentOnBattlefield);
        Assert.True(card.HasEffectiveKeyword("Flying"));
        var change = Assert.Single(changes);
        Assert.Same(recipient, change.Player);
        Assert.Equal(8, change.NewLife - change.PreviousLife);
        Assert.All(table.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().Where(land => land.Name == "Wastes"),
            land => Assert.True(land.IsTapped));
    }
}
