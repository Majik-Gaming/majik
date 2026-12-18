using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Abilities;

/// <summary>
/// "{T}: Add one mana of any color in your commander's color identity."
/// (Command Tower, Arcane Signet and the other cards that print the clause).
/// The colours are those of the combined colour identity of the commanders
/// the permanent's controller began the game with (CR 903.4, 702.124c), read
/// each time the ability is used, so a change of controller changes them. A
/// player with no commander, or whose commander has no colour in its
/// identity, gets no mana: mana of an undefined type is not produced
/// (CR 106.5, 903.4f).
///
/// <para>The line is <see cref="ManaOutputSet.CommanderIdentity"/> on a <see cref="TapManaDef"/>, read by
/// <see cref="CardText.Families.CommanderIdentityManaFamily"/>; every reader of the clause comes here for the
/// identity.</para>
/// </summary>
public static class CommanderIdentityMana
{
    /// <summary>The combined colour identity of <paramref name="player"/>'s
    /// commanders; colourless when the player has none.</summary>
    public static ColorSet IdentityOf(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var identity = ColorSet.Colorless;
        if (player.Game is not { } game) return identity;
        foreach (var commander in game.Commanders.Of(player)) identity |= commander.IdentityAtStart;
        return identity;
    }

    /// <summary>Gives <paramref name="permanent"/> the ability: one mana
    /// ability for each colour (CR 605.1a), usable only while that colour is
    /// in its controller's commanders' colour identity.</summary>
    public static void AddTo(Permanent permanent, Player owner) =>
        OutputSetMana.AddTo(permanent, owner, new ManaOutputSet.CommanderIdentity());
}
