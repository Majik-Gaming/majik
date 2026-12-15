using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Phantom Warrior (7th Edition and reprints, {1}{U}{U}).
///
/// Creature — Illusion Warrior 2/2. Oracle text:
///   "Phantom Warrior can't be blocked."
///
/// ## Implemented (v1)
///
/// - 2/2 <see cref="Creature"/> at {1}{U}{U} with subtypes Illusion, Warrior.
/// - <b>Can't be blocked (CR 509.1b)</b> — <see cref="CombatAbilities.Unblockable"/> is read through layer 6.
///
/// ## Deferred (v1 gaps)
///
/// </summary>
[CardName("Phantom Warrior")]
public static class PhantomWarriorFactory
{
    public const string CardName = "Phantom Warrior";
    public const string PrintedManaCost = "{1}{U}{U}";
    public const int Power = 2;
    public const int Toughness = 2;

    /// <summary>
    /// Construct Phantom Warrior for the named card dispatcher.
    /// </summary>
    public static Creature Create(Player owner) => Create(owner, effects: null);

    /// <summary>
    /// Construct Phantom Warrior with its intrinsic blocking restriction.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="effects">The calling factory’s effects service.</param>
    public static Creature Create(Player owner, ContinuousEffectsService? effects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[]
            {
                CardSubtype.Illusion,
                CardSubtype.Warrior,
            });

        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new KeywordAbility(CombatAbilities.Unblockable, card, owner));

        return card;
    }
}
