using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.TestSupport;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Xunit;

namespace Majik.Core.Tests.Players.Agents;

/// <summary>
/// #4219 — graveyard hate is marked on the ability
/// (<see cref="ActivatedAbility.ExilesGraveyardCards"/>), not read from its
/// wording: Hive of the Eye Tyrant's animation and Psychic Frog's flying are
/// not hate, though their text names a graveyard. Every implemented card is
/// built and its marked abilities counted; the inventory is this list. A new
/// hate card is added here with its marker; a card that only exiles from a
/// graveyard among other things (Scavenging Ooze, Agatha's Soul Cauldron) is
/// not marked.
/// </summary>
[Trait("Category", "Guard")]
public sealed class GraveyardHateInventoryTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    private static readonly Dictionary<string, int> Expected = new(StringComparer.Ordinal)
    {
        ["Apostle of Purifying Light"] = 1,
        ["Carrion Beetles"] = 1,
        ["Cemetery Reaper"] = 1,
        ["Conversion Chamber"] = 1, // the exile comes with a charge counter
        ["Creakwood Ghoul"] = 1,
        ["Crook of Condemnation"] = 2, // one card or every graveyard
        ["Crypt Creeper"] = 1,
        ["Digsite Conservator"] = 1, // up to four cards of one graveyard
        ["Faerie Macabre"] = 1, // activated from the hand
        ["Famished Ghoul"] = 1,
        ["Grave Robbers"] = 1,
        ["Heap Doll"] = 1,
        ["Honored Heirloom"] = 1,
        ["Lantern of the Lost"] = 1,
        ["Magic Pot"] = 1,
        ["Merrow Bonegnawer"] = 1, // the targeted player chooses a card to exile
        ["Mortiphobia"] = 2,
        ["Necrogenesis"] = 1,
        ["Nihil Spellbomb"] = 1,
        ["Rag Dealer"] = 1,
        ["Relic of Progenitus"] = 2, // one card or every graveyard
        ["Remorseful Cleric"] = 1,
        ["Scavenger Grounds"] = 1,
        ["Scrabbling Claws"] = 2, // a player chooses a card, or exile the targeted card and draw
        ["Selesnya Eulogist"] = 1,
        ["Sentinel Totem"] = 1,
        ["Sewerdreg"] = 1, // sacrificed from the battlefield
        ["Soul-Guide Lantern"] = 1, // its draw mode is not hate
        ["Steamclaw"] = 2,
        ["Stonespeaker Crystal"] = 1,
        ["Thraben Heretic"] = 1,
        ["Tormod's Crypt"] = 1,
        ["Tormod's Cryptkeeper"] = 1,
        ["Withered Wretch"] = 1,
    };

    [Fact]
    public void TheMarkedHateAbilities_OverEveryImplementedCard_AreTheListedOnes()
    {
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        using var game = new TestGame();
        foreach (var name in ImplementedCardNames.All)
        {
            if (Repo.GetByName(name) is null) continue;
            ICard card;
            try { card = game.Game.CreateCard(game.Alice, name); }
            catch { continue; }
            var marked = card.Abilities.OfType<IActivatedAbility>().Count(GraveyardHateActivationPolicy.IsGraveyardHate);
            if (marked > 0) found[name] = marked;
        }

        found.Should().BeEquivalentTo(Expected);
    }

    [Theory]
    [InlineData("Hive of the Eye Tyrant")]
    [InlineData("Psychic Frog")]
    [InlineData("Scavenging Ooze")]
    [InlineData("Agatha's Soul Cauldron")]
    public void AnAbilityThatNamesAGraveyard_IsNotHate_UnlessMarked(string name)
    {
        using var game = new TestGame();
        var card = game.Game.CreateCard(game.Alice, name);
        card.Abilities.OfType<IActivatedAbility>().Should().NotContain(a => GraveyardHateActivationPolicy.IsGraveyardHate(a));
    }
}
