using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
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
    /// <param name="definition">Which spells, and whose.</param>
    public SpellsCannotBeCounteredAbility(Permanent source, SpellsCannotBeCounteredDef definition)
    {
        Permanent = source ?? throw new ArgumentNullException(nameof(source));
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
    }

    public Permanent Permanent { get; }
    public SpellsCannotBeCounteredDef Definition { get; }

    public object Source => Permanent;
    public Player Controller => Permanent.Controller ?? Permanent.Owner!;
    public string Description =>
        $"{Definition.Filter} spells{(Definition.YoursOnly ? " you control" : "")} can't be countered";
    public bool IsActive() => true;
    public void ApplyEffect() { }

    /// <summary>Whether this ability covers <paramref name="spell"/> as things are now.</summary>
    private bool Covers(Majik.Core.Spells.Spell spell)
    {
        if (Definition.YoursOnly && !ReferenceEquals(Controller, spell.Controller)) return false;
        IReadOnlySet<ValueObjects.ManaColor>? colors = null;
        return Definition.Filter.Matches(spell.Card, ref colors);
    }

    /// <summary>True when a permanent's ability says <paramref name="spell"/> can't be countered now. It reads the
    /// abilities each permanent has (CR 613.1f, 707.2, 708.2), as <see cref="CastKeywordGrants"/> does, so nothing is
    /// registered that could outlive or miss the source. The bots ask it for each spell on the stack: no allocation.</summary>
    internal static bool Protects(Majik.Core.Spells.Spell spell)
    {
        if (spell.Controller.Game is not { } game) return AnyOf(spell.Controller, spell);
        // A permanent is in its owner's zone and counts for its controller, so every battlefield is read.
        for (var i = 0; i < game.Players.Count; i++)
            if (AnyOf(game.Players[i], spell)) return true;
        return false;
    }

    private static bool AnyOf(Player player, Majik.Core.Spells.Spell spell)
    {
        var battlefield = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < battlefield.Count; i++)
        {
            var abilities = battlefield[i].Abilities;
            for (var j = 0; j < abilities.Count; j++)
                if (abilities[j] is SpellsCannotBeCounteredAbility found && found.Covers(spell)) return true;
        }
        return false;
    }
}
