using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

public partial class FactorySpellsInAGameTests
{
    // CR 601.2f, 109.5. Each row pays the literal discounted price and
    // checks the same spell under the other seat's copy of the reducer.
    [Theory]
    [InlineData("Etherium Sculptor", "Darksteel Ingot", CardSubtype.Forest, "{2}", 2, "{3}", 3)]
    [InlineData("Etherium Sculptor", "Grizzly Bears", CardSubtype.Forest, "{1}{G}", 2, "{1}{G}", 2)]
    [InlineData("Foundry Inspector", "Darksteel Ingot", CardSubtype.Forest, "{2}", 2, "{3}", 3)]
    [InlineData("Dragonlord's Servant", "Shivan Dragon", CardSubtype.Mountain, "{3}{R}{R}", 5, "{4}{R}{R}", 6)]
    [InlineData("Archmage of Runes", "Searing Spear", CardSubtype.Mountain, "{R}", 1, "{1}{R}", 2)]
    [InlineData("Baral, Chief of Compliance", "Searing Spear", CardSubtype.Mountain, "{R}", 1, "{1}{R}", 2)]
    [InlineData("Goblin Electromancer", "Flame Rift", CardSubtype.Mountain, "{R}", 1, "{1}{R}", 2)]
    [InlineData("Goblin Electromancer", "Grizzly Bears", CardSubtype.Forest, "{1}{G}", 2, "{1}{G}", 2)]
    [InlineData("Stormcatch Mentor", "Searing Spear", CardSubtype.Mountain, "{R}", 1, "{1}{R}", 2)]
    [InlineData("Danitha Capashen, Paragon", "Bonesplitter", CardSubtype.Plains, "{0}", 0, "{1}", 1)]
    [InlineData("Danitha Capashen, Paragon", "Pacifism", CardSubtype.Plains, "{W}", 1, "{1}{W}", 2)]
    [InlineData("Emerald Medallion", "Grizzly Bears", CardSubtype.Forest, "{G}", 1, "{1}{G}", 2)]
    [InlineData("Eye of Ugin", "Eldrazi Skyspawner", CardSubtype.Island, "{U}", 1, "{2}{U}", 3)]
    [InlineData("Eye of Ugin", "Darksteel Ingot", CardSubtype.Forest, "{3}", 3, "{3}", 3)]
    [InlineData("Goblin Anarchomancer", "Grizzly Bears", CardSubtype.Forest, "{G}", 1, "{1}{G}", 2)]
    [InlineData("Goblin Anarchomancer", "Vampire Nighthawk", CardSubtype.Swamp, "{1}{B}{B}", 3, "{1}{B}{B}", 3)]
    [InlineData("Goblin Warchief", "Goblin Chieftain", CardSubtype.Mountain, "{R}{R}", 2, "{1}{R}{R}", 3)]
    [InlineData("Heartless Summoning", "Grizzly Bears", CardSubtype.Forest, "{G}", 1, "{1}{G}", 2)]
    [InlineData("Honest Rutstein", "Grizzly Bears", CardSubtype.Forest, "{G}", 1, "{1}{G}", 2)]
    [InlineData("Honest Rutstein", "Darksteel Ingot", CardSubtype.Forest, "{3}", 3, "{3}", 3)]
    [InlineData("Jet Medallion", "Vampire Nighthawk", CardSubtype.Swamp, "{B}{B}", 2, "{1}{B}{B}", 3)]
    [InlineData("Pearl Medallion", "Silvercoat Lion", CardSubtype.Plains, "{W}", 1, "{1}{W}", 2)]
    [InlineData("Ruby Medallion", "Shivan Dragon", CardSubtype.Mountain, "{3}{R}{R}", 5, "{4}{R}{R}", 6)]
    [DeckValidation.Validates("Archmage of Runes", 1)]
    [DeckValidation.Validates("Baral, Chief of Compliance", 1)]
    [DeckValidation.Validates("Danitha Capashen, Paragon", 2)]
    [DeckValidation.Validates("Dragonlord's Servant", 1)]
    [DeckValidation.Validates("Emerald Medallion", 1)]
    [DeckValidation.Validates("Etherium Sculptor", 1)]
    [DeckValidation.Validates("Eye of Ugin", 1)]
    [DeckValidation.Validates("Foundry Inspector", 1)]
    [DeckValidation.Validates("Goblin Anarchomancer", 1)]
    [DeckValidation.Validates("Goblin Electromancer", 1)]
    [DeckValidation.Validates("Goblin Warchief", 1)]
    [DeckValidation.Validates("Heartless Summoning", 1)]
    [DeckValidation.Validates("Honest Rutstein", 2)]
    [DeckValidation.Validates("Jet Medallion", 1)]
    [DeckValidation.Validates("Pearl Medallion", 1)]
    [DeckValidation.Validates("Ruby Medallion", 1)]
    [DeckValidation.Validates("Stormcatch Mentor", 3)]
    public async Task FilteredReducer_PaysTheOfferedPriceAndResolves(string source, string spell,
        CardSubtype land, string discounted, int exact, string undiscounted, int full)
    {
        await PlayCase(controlled: true, discounted, exact, cast: true);
        await PlayCase(controlled: false, undiscounted, full, cast: true);
        if (exact > 0) await PlayCase(controlled: true, discounted, exact - 1, cast: false);

        async Task PlayCase(bool controlled, string cost, int lands, bool cast)
        {
            var alice = new Seat
            {
                Hand = [spell], Battlefield = controlled ? [source] : [],
                Lands = Lands(land, lands), AutoPay = true,
            };
            var bob = new Seat
            {
                Battlefield = (controlled ? Array.Empty<string>() : [source])
                    .Concat(spell == "Pacifism" ? ["Grizzly Bears"] : Array.Empty<string>()).ToArray(),
            };
            var step = new Step(true, spell, () => true)
            {
                Targets = spell switch { "Searing Spear" => ["Bob"], "Pacifism" => ["Grizzly Bears"], _ => [] },
            };
            Table table;
            if (cast && lands > 0)
            {
                table = await CastAndCheckCost(alice, bob, 0, step, cost, lands);
            }
            else
            {
                table = Build(alice, bob);
                var watch = new CostWatch(table, spell, "Normal");
                table.Observe = watch.Observe;
                if (cast)
                {
                    await Play(table, alice, bob, 1, 0, step);
                    watch.Option!.ManaCost.Should().Be(cost);
                    watch.Totals.Should().OnlyContain(total => total == cost);
                }
                else
                {
                    await Play(table, alice, bob, 1, 0);
                    watch.Option.Should().BeNull();
                    watch.Totals.Should().BeEmpty();
                }
                LandsTapped(table.Alice).Should().Be(0);
            }
            var zone = !cast ? ZoneType.Hand : spell is "Searing Spear" or "Flame Rift" ? ZoneType.Graveyard : ZoneType.Battlefield;
            table.Find(table.Alice, spell, zone).Should().NotBeNull();
            table.Bob.LifeTotal.Should().Be(!cast ? 20 : spell switch { "Searing Spear" => 17, "Flame Rift" => 16, _ => 20 });
        }
    }
}
