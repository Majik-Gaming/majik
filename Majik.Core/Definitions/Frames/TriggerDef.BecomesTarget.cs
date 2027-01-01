using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    /// <summary>
    /// A permanent or a player becomes the target of a spell or ability (CR 115.7, 601.2c, 603.2c, 707.10c): the source itself
    /// (<see cref="PrintedReference"/>), its host (<see cref="EnchantedCreature"/>), or any permanent <see cref="What"/> and
    /// <see cref="Whose"/> name, with the players <see cref="Players"/> names. One firing for each matching object of one spell or
    /// ability, asked as it becomes the target; with <see cref="Together"/>, one for the whole spell or ability. A watched
    /// permanent is the firing's "that creature" (CR 608.2h), its controller's opponent or friend is "that player".
    /// </summary>
    public sealed record BecomesTarget(ObjectFilter What, string? PrintedReference = null, TriggerPlayer Who = TriggerPlayer.AnOpponent,
        bool SpellOnly = false, bool FirstEachTurn = false) : TriggerDef
    {
        public bool SaysWhen { get; init; }
        public bool EnchantedCreature { get; init; }

        /// <summary>Whose watched permanents count; "you" for the permanent and player forms.</summary>
        public TriggerPlayer Whose { get; init; } = TriggerPlayer.You;
        public bool Another { get; init; }

        /// <summary>Only an instant or sorcery spell, by its characteristics on the stack (CR 205.2a, 601.2a).</summary>
        public bool InstantOrSorcery { get; init; }

        /// <summary>Only an Aura spell, by its subtypes on the stack (CR 205.3h, 303.4).</summary>
        public bool AuraSpell { get; init; }

        /// <summary>Only an ability; a spell is none (CR 113.1).</summary>
        public bool AbilityOnly { get; init; }

        /// <summary>The players whose being targeted counts beside the permanents: <see cref="TriggerPlayer.You"/> or any.</summary>
        public TriggerPlayer? Players { get; init; }

        /// <summary>"You and/or at least one permanent you control": once for each spell or ability (CR 603.2c).</summary>
        public bool Together { get; init; }

        /// <summary>The event is about a permanent other than the source and its host.</summary>
        internal bool Watches => PrintedReference is null && !EnchantedCreature && Players is null;

        /// <summary>"It" may be a creature, so an instruction about "that creature" has one.</summary>
        internal bool NamesCreature => EnchantedCreature || Watches && IsCreature(What);

        internal override string? PrintedSourceReference => PrintedReference;
        internal override Referent Referent => PrintedReference is not null ? Referent.Source
            : Players is not null ? Referent.TriggeringPlayer : Referent.TriggeringPermanent;

        // CR 603.2: "that player" is the controller of the spell or ability, whatever else the event names.
        internal override Referent ReferentInInstruction(string words) =>
            Watches && words.Contains("that player", StringComparison.Ordinal) ? Referent.TriggeringPlayer : Referent;

        internal override bool SupportsOnceEachTurn => PrintedReference is null && !EnchantedCreature;

        internal override string Words => BecomesTargetTriggerFamily.WordsOf(this);

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            new PermanentsBecomeTargetsCondition(this, builtFor);

        private static bool IsCreature(ObjectFilter filter) => filter switch
        {
            ObjectFilter.And(var left, var right) => IsCreature(left) || IsCreature(right),
            ObjectFilter.Or(var left, var right) => IsCreature(left) && IsCreature(right),
            ObjectFilter.HasCardType { Type: CardType.Creature } => true,
            ObjectFilter.HasCardSubtype(var subtype) => CreatureTypes.IsCreatureType(subtype),
            _ => false,
        };
    }
}
