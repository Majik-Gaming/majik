using Majik.Core.Cards;
using Majik.Core.Effects;

namespace Majik.Core.CardData;

/// <summary>
/// CR 614.12. Register the entry choice for a permanent that declares a <see cref="ColorChoice"/>.
/// A mana binder or factory declares the choice. Every build path uses this binder to ask once.
/// </summary>
public static class ChooseColorPermanentBinder
{
    /// <summary>
    /// Register the choice for <paramref name="card"/> if it has one and is not already registered.
    /// Returns whether a replacement was registered.
    /// </summary>
    public static bool Bind(ICard card, ReplacementBus replacements)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(replacements);

        var choice = ColorChoice.Of(card);
        if (choice is null || replacements.Registered<ZoneMoveIntent>().OfType<ChooseColorReplacement>().Any(r => r.IsFor(card))) return false;

        replacements.Register(new ChooseColorReplacement(card, choice));
        return true;
    }
}
