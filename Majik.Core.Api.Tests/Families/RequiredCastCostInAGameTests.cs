using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[WholeCards.OwnCardRows("Checks how required prices interact with casting routes, return triggers and bot choices.")]
public sealed partial class RequiredCastCostInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VillageRitesPaysTheChosenCreatureBeforePriority(int seats)
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Village Rites")!;
        var generated = DefinitionGenerator.GenerateReplacing(row, typeof(RequiredCastCostInAGameTests));
        Assert.True(generated.Card is not null, string.Join("\n", generated.Refusals));

        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var spell = game.Place(you, (Card)DefinitionBuild.Build(generated.Card!.Definition, you), ZoneType.Hand);
        game.AddMana(you, "{B}");
        Assert.DoesNotContain(OfferedPriorityActions.For(game.Context(you), game.Services.Effects),
            action => action is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, spell));

        var first = game.Place(you, "Memnite");
        var second = game.Place(you, "Grizzly Bears");
        game.Script(you).QueueChoice(_ => [second]);
        var library = you.Zones.Library.GetCards().Count();

        Assert.True(await game.CastAsync(you, spell));
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(library, you.Zones.Library.GetCards().Count());
        await game.ResolveAsync();
        Assert.Equal(library - 2, you.Zones.Library.GetCards().Count());
    }
}
