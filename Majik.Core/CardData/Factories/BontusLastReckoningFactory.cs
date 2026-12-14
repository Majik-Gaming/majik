using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Bontu's Last Reckoning (Hour of Devastation,
/// {1}{B}{B}).
///
/// Sorcery. Oracle text (verified against Scryfall):
///   "Destroy all creatures. Lands you control don't untap during your
///    next untap step."
///
/// The factory builds the card from its embedded JSON definition. The spell is
/// bound from its text, one template for each sentence
/// (<see cref="SpellTemplates.Templates.Destroy.DestroyAllCreaturesTemplate"/>,
/// <see cref="SpellTemplates.Templates.Control.SkipNextUntapStepTemplate"/>).
/// </summary>
[CardName("Bontu's Last Reckoning")]
public static class BontusLastReckoningFactory
{
    public const string CardName = "Bontu's Last Reckoning";
    public const string Slug = "bontus-last-reckoning";
    public const string PrintedManaCost = "{1}{B}{B}";

    /// <summary>
    /// Build the Bontu's Last Reckoning sorcery shape (Sorcery, black,
    /// {1}{B}{B}) from the embedded JSON definition. This is the overload
    /// <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Sorcery Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var def = CardDefinitionLoader.FromEmbeddedResource(Slug);
        return (Sorcery)CardDefinitionFactory.Build(def, owner);
    }
}
