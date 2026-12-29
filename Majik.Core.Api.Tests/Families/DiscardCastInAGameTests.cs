using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DiscardCastInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PrintedMadnessCanCastAZeroCostCreatureInCleanup(int seats)
    {
        var alice = new Seat(Hand: ["Basking Rootwalla", "Wastes", "Wastes", "Wastes",
            "Wastes", "Wastes", "Wastes", "Wastes"]);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var rootwalla = table.In(table.Alice, ZoneType.Hand, "Basking Rootwalla");
        table.PreferTargets.Add(rootwalla.InstanceId);

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Battlefield, rootwalla.Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheOwnerChoosesBetweenMadnessAndRestInPeace(bool chooseMadness)
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Blazing Rootwalla", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"]),
            new Seat(Battlefield: ["Rest in Peace"]));
        using var facade = table.Facade;
        var rootwalla = table.In(table.Alice, ZoneType.Hand, "Blazing Rootwalla");
        table.PreferTargets.Add(rootwalla.InstanceId);
        var orders = new List<PromptDto>();
        table.ChoiceAnswer = prompt =>
        {
            if (prompt.ChoiceOptions is not { Count: 2 } choices
                || !choices.Any(option => option.Label.StartsWith("Madness", StringComparison.Ordinal)))
                return null;
            orders.Add(prompt);
            var selected = choices.Single(option =>
                option.Label.StartsWith(chooseMadness ? "Madness" : "Rest in Peace", StringComparison.Ordinal));
            return new ChoiceCommand(prompt.ChoiceView!.Kind, [selected.Id]);
        };

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Equal(table.Alice.Id, Assert.Single(orders).PlayerId);
        Assert.Equal(chooseMadness ? ZoneType.Battlefield : ZoneType.Exile, rootwalla.Zone);
        Assert.Equal(chooseMadness, table.Prompts.Any(prompt =>
            prompt.ModeOptions?.Any(option => option.Text.Contains("for Madness", StringComparison.Ordinal)) == true));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task MayhemIsAnAlternativePriceForTheDiscardedObjectThisTurn(int seats, bool cast)
    {
        const string name = "Electro's Bolt";
        var alice = new Seat(Hand: ["Faithless Looting", name, "Memnite"],
            Battlefield: ["Mountain", "Mountain", "Mountain"], Graveyard: [name], Library: ["Wastes", "Wastes"]);
        var bob = new Seat(Battlefield: ["Grizzly Bears"]);
        var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var bolt = table.In(table.Alice, ZoneType.Hand, name);
        var other = table.In(table.Alice, ZoneType.Graveyard, name);
        var looting = table.In(table.Alice, ZoneType.Hand, "Faithless Looting");
        var bears = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.AddRange([bolt.InstanceId, table.In(table.Alice, ZoneType.Hand, "Memnite").InstanceId, bears.InstanceId]);
        table.ChoiceTake = 2;

        var offered = false;
        var castSent = false;
        await table.RunAsync(prompt =>
        {
            if (facade.ActivePlayerId != table.Alice.Id || !table.IsMain || table.StackCount != 0) return null;
            if (looting.Zone == ZoneType.Hand) return LiveTable.Cast(looting);
            var options = prompt.LegalActions!.CastOptions ?? [];
            Assert.DoesNotContain(options, option => option.CardInstanceId == other.InstanceId);
            var price = options.SingleOrDefault(option => option.CardInstanceId == bolt.InstanceId);
            if (table.BobHadATurn || castSent)
            {
                Assert.Null(price);
                return null;
            }
            Assert.NotNull(price);
            Assert.Equal("{1}{R}", price.ManaCost);
            Assert.Contains("Mayhem", price.Label);
            offered = true;
            if (!cast) return null;
            castSent = true;
            return new CastSpellCommand(bolt.InstanceId, [bears.InstanceId], null, null, price.Id);
        }, maxTurns: seats + 1);

        Assert.Empty(table.Problems);
        Assert.True(offered);
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
        Assert.Equal(cast ? ZoneType.Graveyard : ZoneType.Battlefield, bears.Zone);
    }
}
