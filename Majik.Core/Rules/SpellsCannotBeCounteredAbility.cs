using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.Rules;

/// <summary>
/// "[Creature] spells [you control] can't be countered." on a permanent (CR 101.2, 604.1, 611.3a). It is a static
/// ability, so it holds while the permanent is on the battlefield and has it, for whoever controls the permanent then.
/// Nothing is written on a spell: <see cref="CounterRules.CanBeCountered"/> asks as something would counter it, which
/// covers a spell already on the stack when the source arrives and ends when the source goes (CR 400.7).
/// </summary>
public sealed class SpellsCannotBeCounteredAbility : IStaticAbility
{
    /// <param name="source">The permanent that has the ability.</param>
    /// <param name="yoursOnly">"You control": only its controller's spells (CR 109.5).</param>
    /// <param name="types">The card types covered, any one of which is enough; none for every spell.</param>
    public SpellsCannotBeCounteredAbility(Permanent source, bool yoursOnly, params CardType[] types)
    {
        Permanent = source ?? throw new ArgumentNullException(nameof(source));
        YoursOnly = yoursOnly;
        Types = [.. types];
    }

    public Permanent Permanent { get; }
    public bool YoursOnly { get; }
    public IReadOnlyList<CardType> Types { get; }

    public object Source => Permanent;
    public Player Controller => Permanent.Controller ?? Permanent.Owner!;
    public string Description =>
        $"{(Types.Count == 0 ? "" : string.Join(" and ", Types) + " ")}spells{(YoursOnly ? " you control" : "")} can't be countered";
    public bool IsActive() => true;
    public void ApplyEffect() { }

    /// <summary>Whether this ability covers <paramref name="spell"/> as things are now.</summary>
    private bool Covers(Majik.Core.Spells.Spell spell)
    {
        if (YoursOnly && !ReferenceEquals(Controller, spell.Controller)) return false;
        if (Types.Count == 0) return true;
        foreach (var type in Types)
            if (CurrentTypes.HasType(spell.Card, type)) return true;
        return false;
    }

    /// <summary>True when a permanent's ability says <paramref name="spell"/> can't be countered now.</summary>
    internal static bool Protects(Majik.Core.Spells.Spell spell)
    {
        // A permanent is in its owner's zone and counts for its controller, so every battlefield is read.
        foreach (var player in spell.Controller.Game?.Players ?? [spell.Controller])
            foreach (var card in player.Zones.Battlefield.GetCards())
            {
                if (card is not Permanent permanent) continue;
                foreach (var ability in permanent.Abilities)
                    if (ability is SpellsCannotBeCounteredAbility found && found.Covers(spell)) return true;
            }

        return false;
    }
}
