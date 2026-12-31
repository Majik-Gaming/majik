using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>For each printed kind of card, one that is of it and one that is not, written out from the words and read by
/// nothing of the engine.</summary>
internal static class HandCards
{
    private static readonly Dictionary<string, (string Match, string Miss)> Kinds = new(StringComparer.Ordinal)
    {
        ["land"] = ("Forest", "Grizzly Bears"),
        ["basic Forest"] = ("Forest", "Island"),
        ["basic land"] = ("Forest", "Lotus Field"),
        ["creature"] = ("Grizzly Bears", "Forest"),
        ["creature with total power and toughness 5 or less"] = ("Thalia, Heretic Cathar", "Hill Giant"),
        ["creature or Spacecraft"] = ("Grizzly Bears", "Forest"),
        ["Elemental creature"] = ("Fire Elemental", "Grizzly Bears"),
        ["Hero creature"] = ("Amateur Hero", "Grizzly Bears"),
        ["planeswalker"] = ("Chandra, Torch of Defiance", "Grizzly Bears"),
        ["cheap creature"] = ("Grizzly Bears", "Serra Angel"),
        ["green creature"] = ("Grizzly Bears", "Walking Corpse"),
        ["red creature"] = ("Raging Goblin", "Grizzly Bears"),
        ["blue or red creature"] = ("Raging Goblin", "Grizzly Bears"),
        ["multicolored creature"] = ("Watchwolf", "Grizzly Bears"),
        ["artifact"] = ("Sol Ring", "Grizzly Bears"),
        ["historic permanent"] = ("Sol Ring", "Grizzly Bears"),
        ["Equipment"] = ("Bonesplitter", "Sol Ring"),
        ["Goblin permanent"] = ("Raging Goblin", "Grizzly Bears"),
        ["Minotaur permanent"] = ("Hurloon Minotaur", "Grizzly Bears"),
        ["Faerie permanent"] = ("Zephyr Sprite", "Grizzly Bears"),
        ["permanent"] = ("Forest", "Lightning Bolt"),
    };

    internal static (string Match, string Miss) Of(string noun) => Kinds.TryGetValue(noun, out var cards)
        ? cards : throw new ArgumentException($"The games have no card for \"{noun}\".", nameof(noun));

    /// <summary>The noun and whether the card enters tapped, from "you may put a (noun) card from your hand onto the
    /// battlefield( tapped)".</summary>
    internal static (string Noun, bool Tapped) Read(string words)
    {
        var text = words.TrimEnd('.');
        var tapped = text.EndsWith(" tapped", StringComparison.Ordinal);
        var from = text.IndexOf("ou may put ", StringComparison.Ordinal) + "ou may put ".Length;
        var noun = text[from..text.IndexOf(" card from your hand onto the battlefield", StringComparison.Ordinal)];
        return (noun[(noun.IndexOf(' ') + 1)..], tapped);
    }

    internal static Card Hold(TestGame game, Player player, string name) => (Card)game.Place(player, name, ZoneType.Hand);
}
