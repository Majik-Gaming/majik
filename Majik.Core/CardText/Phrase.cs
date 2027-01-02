using Majik.Core.CardData;
using Majik.Core.CardText.Families;

namespace Majik.Core.CardText;

/// <summary>
/// The text a family is asked to read: a whole phrase in its slot. The card is given when the
/// phrase is a printed line, because some readers depend on the card's types (a keyword line
/// is a creature's; the same words on a Vehicle are not read). <see cref="Referent"/> is what a
/// pronoun in the phrase stands for, as the trigger before it says (CR 603.2).
/// </summary>
public readonly record struct Phrase(string Text, CardEntity? Card = null, Definitions.Referent Referent = Definitions.Referent.None)
{
    // Established by the grammar before it asks individual whole-line families.
    internal PrintedLine? Occurrence { get; init; }

    // One instruction of a line of several (CR 608.2c). A reader whose words no frame has games for reads only these.
    internal bool AsStep { get; init; }

    // The reader has games for exactly X targets, with X in the cost (CR 601.2b-c). No other reader is given that count.
    internal bool ExactX { get; init; }

    // An activation reads a destroyed group whose mana value bound it alone can supply: its X, or a count of its source,
    // alone or with the players its source dealt combat damage (CR 107.3a, 602.2b, 608.2h). No other reader is given those.
    internal bool ActivatedBounds { get; init; }
    internal bool AnnouncesTargetComparisonX { get; init; }

    // This frame supplies the operands of a token batch (CR 107.3a, 107.3m, 608.2h).
    internal bool ReadsTokenBatchAmount { get; init; }

    // "Mana spent to cast this spell" refers to the resolving spell's own receipt (CR 601.2h, 707.10).
    internal bool ReadsTokenSpellPayment { get; init; }

    // The outcome of a called flip supplies this token instruction (CR 705.2).
    internal bool ReadsWinningFlipToken { get; init; }

    // One clause in a list of token kinds created by the same instruction.
    internal bool IsTokenListItem { get; init; }

    // The meaning of a single event amount supplied by the trigger before this instruction.
    internal TriggerAmountKind EventAmount { get; init; }

    // A preceding instruction names this one legal permanent target (CR 608.2b, 608.2h).
    internal int? ReferencedTarget { get; init; }

    // The preceding instruction names a spell, whose announced X contributes to mana value (CR 202.3e).
    internal bool ReferencesSpellTarget { get; init; }

    // A single creature was specified as a cost of this activation or spell (CR 601.2h, 602.2b).
    internal bool ReadsPaidCreature { get; init; }

    // The event supplies "that player" (CR 603.2, 608.2h).
    internal bool HasNamedPlayer { get; init; }

    // The event can name the exact spell cast (CR 601.2i, 608.2h).
    internal bool HasExactCast { get; init; }

    internal bool HasTargetingSpell { get; init; }

    // The event names the spell or ability that chose its targets (CR 603.2).
    internal bool HasTargetingEntry { get; init; }

    // The event supplies the spell's announced mana value and card types (CR 202.3e, 601.2i).
    internal bool HasAnnouncedCastCharacteristics { get; init; }
}
