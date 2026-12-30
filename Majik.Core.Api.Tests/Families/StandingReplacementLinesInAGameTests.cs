using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(DamageDoubledFamily.FamilyName)]
public sealed class DamageDoubledLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Plays(CardEntity card, PrintedLine line) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlayDamage(name, 2));

    private static readonly string[] DamageCards =
    [
        "Angrath's Marauders", "Calamity Bearer", "Charging Tuskodon", "Dictate of the Twin Gods", "Fiendish Duo",
        "Fire Servant", "Furnace of Rath", "Goldnight Castigator", "Gratuitous Violence", "Twinflame Tyrant",
    ];

    public static TheoryData<string, int> Damagers()
    {
        var rows = new TheoryData<string, int>();
        foreach (var name in DamageCards.Where(name => NamedCardFactory.DeclaredDefinitionOf(name) is not null))
        {
            rows.Add(name, 2);
            rows.Add(name, 4);
        }
        return rows;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Damagers))]
    public Task ItsDamageReplacementWorks(string name, int seats) => PlayDamage(name, seats);

    private static async Task PlayDamage(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        using var scope = game.Game.EnterScope();
        var source = await game.EnterAsync(game.Alice, name);
        var giant = game.Place(game.Alice, "Hill Giant");
        var opposingGiant = game.Place(game.Bob, "Hill Giant");
        var ownWall = game.Place(game.Alice, "Wall of Stone");
        var foe = game.Players[^1];
        var doublesEveryone = name is "Dictate of the Twin Gods" or "Furnace of Rath";
        var doublesToFoe = doublesEveryone || name is "Fiendish Duo" or "Twinflame Tyrant" or "Calamity Bearer"
            or "Angrath's Marauders" or "Gratuitous Violence";
        var doublesToWall = doublesEveryone || name is "Calamity Bearer" or "Angrath's Marauders" or "Gratuitous Violence";
        Assert.Equal(doublesToFoe ? 2 : 1, DamageFunnel.Deal(foe, 1, giant));
        Assert.Equal(doublesToWall ? 2 : 1, DamageFunnel.Deal(ownWall, 1, giant));
        Assert.Equal(doublesEveryone || name == "Goldnight Castigator" ? 2 : 1,
            DamageFunnel.Deal(game.Alice, 1, opposingGiant));
        if (name == "Goldnight Castigator") Assert.Equal(2, DamageFunnel.Deal(source, 1, opposingGiant));
        if (name == "Charging Tuskodon")
        {
            Assert.Equal(1, DamageFunnel.Deal(foe, 1, source));
            Assert.Equal(2, DamageFunnel.Deal(foe, 1, source, combat: true));
            Assert.Equal(1, DamageFunnel.Deal(ownWall, 1, source, combat: true));
        }
        if (name == "Fire Servant")
        {
            var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
            game.AddMana(game.Alice, "{R}");
            var life = foe.LifeTotal;
            Assert.True(await game.CastAsync(game.Alice, bolt, foe));
            await game.ResolveAsync();
            Assert.Equal(life - 6, foe.LifeTotal);
        }

        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(1, DamageFunnel.Deal(foe, 1, giant));
    }

    [Theory]
    [InlineData("If a creature would deal damage to a permanent or player, it deals triple that damage instead.")]
    [InlineData("If a creature would deal damage to a permanent or player, it deals double that damage to that player instead.")]
    [InlineData("If a creature would deal combat damage this turn, it deals double that damage instead.")]
    public void AReplacementCannotChangeTheRecipientOrInventATiming(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Enchantment", OracleText = text };
        Assert.Null(new DamageDoubledFamily().Read(card, text));
    }
}

[PlaysFamily(CounterPlacementFamily.FamilyName)]
public sealed class CounterPlacementLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Plays(CardEntity card, PrintedLine line) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null;

    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        var games = new CounterPlacementInAGameTests();
        await games.LoreOnEntryAndAtPrecombatMain(name, true, 2, 2);
        await games.LoreOnEntryAndAtPrecombatMain(name, false, 0, 0);
    });
}
