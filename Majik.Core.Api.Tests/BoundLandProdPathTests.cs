using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>Builds real land seed shells through <see cref="GameFacade.Create"/> and inspects the
/// live abilities and vanilla-shell signal the pool and bot-deck audits use.</summary>
[OwnCardRows("the production deck build exposes each land's bound abilities and vanilla-shell signal")]
public class BoundLandProdPathTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    /// <summary>Build the named cards' real seed shells through the production
    /// GameFacade binder chain and return them by name.</summary>
    private static IReadOnlyDictionary<string, ICard> BuildThroughProd(params string[] names)
    {
        var shells = new List<ICard>();
        foreach (var n in names)
        {
            var e = Repo.GetByName(n)!;
            var parsed = TypeLineParser.Parse(e.TypeLine);
            ICard c = parsed.Types.Contains(CardType.Land)
                ? new Land(e.Name, parsed.Supertypes, parsed.Subtypes)
                : parsed.Types.Contains(CardType.Enchantment)
                    ? new Enchantment(e.Name, e.ManaCost ?? "", parsed.Supertypes, parsed.Subtypes)
                    : new Card(e.Name, e.ManaCost ?? "", parsed.Types, parsed.Supertypes, parsed.Subtypes);
            shells.Add(c);
        }

        var facade = GameFacade.Create("A", "B", shells, System.Array.Empty<ICard>(), cardRepo: Repo);
        var byName = new Dictionary<string, ICard>(StringComparer.Ordinal);
        foreach (var c in facade.Alice.Zones.GetZone(ZoneType.Library).GetCards())
            byName.TryAdd(c.Name, c);
        return byName;
    }

    // -----------------------------------------------------------------------
    // Formerly Stub (0 abilities) — now carry their bound mana abilities.
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("Reflecting Pool", 7)]   // WUBRG + {C} dynamic mana abilities, and one for an empty set (CR 106.5)
    [InlineData("Boseiju, Who Shelters All", 1)] // {T}, Pay 2 life: Add {C}
    [InlineData("Sunken Citadel", 2)]    // 1 chosen-colour single + 1 restricted-double (CR 614.12)
    [InlineData("Temple of the Dragon Queen", 1)] // 1 chosen-colour single-pip (CR 614.12)
    public void FormerlyStubLand_NowHasBoundManaAbilities(string name, int expectedManaAbilities)
    {
        var card = BuildThroughProd(name)[name];

        card.IsVanillaShell.Should().BeFalse(
            $"{name} is no longer a do-nothing vanilla shell in prod");
        card.Abilities.OfType<IManaAbility>().Should().HaveCount(expectedManaAbilities);
    }

    // -----------------------------------------------------------------------
    // Formerly MissingTrigger — now carry their bound triggered ability.
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("Glimmervoid")]     // end-step conditional sac
    [InlineData("Abraded Bluffs")]  // ETB deal 1 to target opponent
    [InlineData("Witch's Cottage")] // enters-untapped recur
    public void FormerlyMissingTriggerLand_NowHasBoundTrigger(string name)
    {
        var card = BuildThroughProd(name)[name];

        card.Abilities.OfType<ITriggeredAbility>().Should().NotBeEmpty(
            $"{name}'s oracle trigger is bound through the prod binder chain");
    }

    [Theory]
    [InlineData("Urborg, Tomb of Yawgmoth")]
    [InlineData("Yavimaya, Cradle of Growth")]
    public void AdditiveLand_BuildsWithItsStaticAbilityFromTheDefinition(string name)
    {
        var card = BuildThroughProd(name)[name];
        card.IsVanillaShell.Should().BeFalse();
        card.Abilities.Should().ContainSingle();
        ((Card)card).Definition!.Faces[0].Abilities.OfType<AbilityDef.Static>().Should().ContainSingle();
        card.Abilities.OfType<IManaAbility>().Should().BeEmpty("the added basic land type supplies mana only on the battlefield");
    }
}
