using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>CR 601.2i, 603.2, 707.10: the controller of this ability casts a spell of a kind, or a copy of one is put on
    /// the stack under their control. Its own record, not a flag of <see cref="SpellCast"/>: no reader proved by casts
    /// alone takes it.</summary>
    public sealed record SpellCastOrCopied : TriggerDef
    {
        public SpellCastOrCopied(CostSpellFilter spell)
        {
            ArgumentNullException.ThrowIfNull(spell);
            if (!SpellCast.ReadsTheSpellAlone(spell)) throw new ArgumentOutOfRangeException(nameof(spell));
            Spell = spell;
        }

        public CostSpellFilter Spell { get; }

        internal override string Words => CardText.Families.SpellCastOrCopyTriggerFamily.WordsOf(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) => Triggers.OnYouCastOrCopySpell(builtFor, Spell);
    }
}
