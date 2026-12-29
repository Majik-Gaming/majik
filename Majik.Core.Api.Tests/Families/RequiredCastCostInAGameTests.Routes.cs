using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RequiredCastCostInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACommanderPaysItsTaxAndItsRequiredPrice(int seats)
    {
        const string name = "Isamaru, Hound of Konda";
        var commander = CardDefinition.Creature(name, "{W}", 2, 2)
            .WithSupertype(CardSupertype.Legendary)
            .WithAbility(new CastWayDef(CastCostRows.ReadRequired("sacrifice a creature"))).Build();
        var opponent = new TestSeat(Commanders: ["Ghalta, Primal Hunger"]);
        using var game = new TestGame(new(Commanders: [name]), opponent, seats == 4 ? opponent : null,
            format: GameFormat.Commander, dave: seats == 4 ? opponent : null,
            definitions: new Dictionary<string, CardDefinition> { [name] = commander });
        var you = game.Alice;
        var card = Assert.Single(game.CommandersOf(you));
        game.Game.Commanders.NoteCastFromCommandZone(card, you);
        var fodder = game.Place(you, "Grizzly Bears");
        game.AddMana(you, "{W}");
        Assert.Empty(Offers(game, card));
        game.AddMana(you, "{2}");

        var offer = Assert.Single(Offers(game, card));
        Assert.True(await game.ActAsync(you, offer));
        Assert.Equal(3, Assert.IsType<Spells.Spell>(game.Services.Stack.Top).TotalManaSpentThisCast);
        Assert.Equal(ZoneType.Graveyard, fodder.Zone);
        await game.ResolveAsync();
        Assert.True(card.IsPresentOnBattlefield);
    }

    [Fact]
    public async Task ACreatureCanProduceManaAndThenPayARequiredSacrifice()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = PlaceGenerated(game, "Demon of Catastrophes");
        var elf = (Permanent)game.Place(you, "Llanowar Elves");
        elf.ClearSummoningSickness();
        game.AddMana(you, "{1}{B}{B}");
        game.Script(you).QueueManaFrom(elf);

        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, card))));
        Assert.True(you.ManaPool.IsEmpty);
        Assert.Equal(ZoneType.Graveyard, elf.Zone);
        await game.ResolveAsync();
        Assert.True(card.IsPresentOnBattlefield);
    }

    [Fact]
    public async Task SacrificingTheSpellsOnlyTargetLeavesNothingToResolve()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = PlaceGenerated(game, "Bone Splinters");
        var creature = game.Place(you, "Grizzly Bears");
        var countered = game.Record<SpellCounteredEvent>();
        game.AddMana(you, "{B}");

        Assert.True(await game.CastAsync(you, card, creature));
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Empty(countered);
        await game.ResolveAsync();
        Assert.Equal(SpellCounterReason.AllTargetsIllegal, Assert.Single(countered).Reason);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task TheOfferAndThePaymentChoiceUseTheSameCreatures(int count)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = PlaceGenerated(game, "Village Rites");
        var creatures = Enumerable.Range(0, count).Select(_ => game.Place(you, "Grizzly Bears")).ToArray();
        game.AddMana(you, "{B}");
        if (count == 0)
        {
            Assert.Empty(Offers(game, card));
            return;
        }

        if (count > 1)
            game.Script(you).QueueChoice(candidates =>
            {
                Assert.Equal(count, candidates.Count);
                return [creatures[^1]];
            });
        Assert.True(await game.ActAsync(you, Assert.Single(Offers(game, card))));
        Assert.Equal(ZoneType.Graveyard, creatures[^1].Zone);
        Assert.All(creatures.SkipLast(1), other => Assert.True(other.IsPresentOnBattlefield));
    }
}
