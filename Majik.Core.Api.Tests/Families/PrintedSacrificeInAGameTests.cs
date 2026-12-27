using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PrintedSacrificeInAGameTests
{
    private const string Rite = "Rite of Oblivion";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RiteRequiresOnePaymentFromEachZone(int seats)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Rite)!;
        var generated = DefinitionGenerator.Generate(row);
        Assert.True(generated.Card is not null, string.Join("\n", generated.Refusals));

        using var game = NodePilot.Table.New(NodePilot.Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var rite = game.Place(you, Rite, ZoneType.Hand);
        var target = game.Place(foe, "Grizzly Bears");
        game.Place(you, "Dryad Arbor");
        game.AddMana(you, "{W}{B}");
        Assert.False(Offered());
        var first = ScenarioKit.Steal(game, foe, you, "Memnite");
        Assert.True(Offered());
        Assert.True(await game.CastAsync(you, rite, target));
        Assert.Equal(ZoneType.Graveyard, first.Zone);
        Assert.Same(foe, first.Owner);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, target.Zone);
        Assert.Equal(ZoneType.Graveyard, rite.Zone);

        game.AddMana(you, "{2}{W}{B}");
        game.Place(foe, "Hill Giant");
        Assert.False(Offered());
        var second = game.Place(you, "Grizzly Bears");
        game.Script(you).QueueTargets([second]);
        Assert.True(await game.ActAsync(you, Offer().Single()));
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, rite.Zone);

        bool Offered() => Offer().Any();
        IEnumerable<PriorityAction.CastSpell> Offer() =>
            OfferedPriorityActions.For(game.Context(you), game.Services.Effects)
                .OfType<PriorityAction.CastSpell>().Where(action => ReferenceEquals(action.Card, rite));
    }
}
