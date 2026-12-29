using Majik.Core.CardData;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "These games play both faces and the countered Adventure path in api-tests.")]
[OwnCardRows("Whether the creature can be cast from exile after its Adventure resolves or is countered.")]
public sealed class ReleasedAdventuresInAGameTests
{
    public static TheoryData<string, int> Cards()
    {
        var data = new TheoryData<string, int>();
        const string file = "Majik.Core.Api.Tests/Definitions/released-cards/conditional-bonuses-living-weapon-and-spells.txt";
        foreach (var entry in Ratchet.Rows(Ratchet.Working.Read(file)))
            if (EmbeddedCardRepository.Shared.GetByName(entry[0]) is { Layout: "adventure" })
            {
                data.Add(entry[0], 2);
                data.Add(entry[0], 4);
            }
        return data;
    }

    // CR 716.3d: only a resolved Adventure gives permission to cast the creature from exile.
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task AnAdventureEvadesTheGraveyardOnlyWhenItResolves(string name, int seats)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var adventure = FaceCast.Printing(row, Majik.Core.CardText.PrintedLines.Of(row).Last());
        var face = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[1].Spell!;
        Assert.True(adventure.IsInset);

        foreach (var countered in new[] { false, true })
        {
            using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);
            var you = game.Alice;
            var creature = (Card)game.Place(you, name, ZoneType.Hand);
            var target = game.Place(you, "Grizzly Bears");
            game.AddMana(you, FaceCast.PoolMana(adventure.ManaCost));
            Assert.True(await adventure.CastAsync(game, you, creature, face.Targets.Count == 0 ? [] : [target]));
            if (countered) await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
            await game.ResolveAsync();

            Assert.Equal(countered ? ZoneType.Graveyard : ZoneType.Exile, creature.Zone);
            game.AddMana(you, FaceCast.PoolMana(FaceCast.Front(row).ManaCost));
            var offered = PlayPermissions.Casts(you, game.Players, you, 1)
                .Where(way => way.Card == creature).ToArray();
            if (countered) Assert.Empty(offered);
            else
            {
                var way = Assert.Single(offered);
                Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(creature, [], AlternativeCost: way.Cost)));
                await game.ResolveAsync();
                Assert.True(creature.IsPresentOnBattlefield);
                Assert.IsAssignableFrom<Creature>(creature);
            }
        }
    }
}
