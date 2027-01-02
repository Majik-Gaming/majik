using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>
/// A number an instruction fixes as it resolves (CR 608.2h): evaluated once, and
/// the result is a constant in the effect it creates. It is not
/// <see cref="Layers.Quantity"/>, which a static ability's effect re-reads in the
/// view on every pass (CR 604.3, 611.3a, 613). A number that is counted or read
/// from the game ("for each", "equal to") can use <see cref="InView"/> over a
/// <see cref="Layers.Quantity"/> expression evaluated once at resolution.
/// </summary>
public abstract partial record QuantityDef : IDefinitionData
{
    private protected QuantityDef() { }

    /// <summary>The announced X (CR 107.3, 601.2b, 602.2b).</summary>
    public static QuantityDef AnnouncedX { get; } = new X();

    public static QuantityDef Of(int value) => new Fixed(value);

    /// <summary>The number the card prints, "-0" included; null for one only known as the instruction resolves.</summary>
    internal virtual int? Printed => null;

    /// <summary>The signed coefficient of X, or zero for a fixed zero axis.</summary>
    internal virtual int? XMultiplier => Printed == 0 ? 0 : null;

    /// <summary>The printed multiplier when this quantity counts the resolving controller's opponents (CR 608.2h).</summary>
    internal virtual int? OpponentMultiplier => null;

    /// <summary>What is counted as the instruction resolves, and the number "for each" one of them ("equal to the number
    /// of" has none); null for a number that is not such a count.</summary>
    internal virtual (Layers.Quantity Expression, int? Each)? AsCounted => null;

    /// <summary>The words of what is counted, as "the number of [nouns]" (<paramref name="plural"/>) or "for each [noun]"
    /// says it; null for a number that is not a count.</summary>
    internal virtual string? CountedNoun(bool plural) => null;

    /// <summary>The words of a counted value that is neither a fixed number nor a count of nouns.</summary>
    internal virtual string? CountValueWords => null;

    /// <summary>The count before the plural noun in a sacrifice instruction, when this quantity has that wording.</summary>
    internal virtual string? SacrificeCountWords => null;

    /// <summary>The source quantity's wording after "where X is", when it has such wording (CR 608.2h).</summary>
    internal virtual string? SourceCountWords => null;

    internal virtual string? PrintedObjectAmount => null;

    /// <summary>A bound object's amount printed as the size of a token batch (CR 608.2h).</summary>
    internal virtual string? TokenBatchObjectWords => null;

    internal virtual string? ObjectAmountSelf => null;

    internal virtual TriggerOffer ObjectAmountOffer => EventAmountOffer;

    /// <summary>This amount names an announced target rather than the source or the game as a whole.</summary>
    internal virtual bool ReadsTargetSlot => false;

    internal virtual bool RequiresCreatureTarget => false;

    /// <summary>The target amount after the original battlefield object left (CR 608.2h).</summary>
    internal virtual int? FromLastTargetView(Cards.ObjectSnapshot last) => null;

    internal virtual int? ForecastOnTarget(Cards.Permanent target) => null;

    internal virtual int? ForecastOnPayment(Cards.Permanent payment) => null;

    internal virtual int? ForecastFromFiring(Abilities.TriggeredAbility firing) => null;
    internal virtual int ForecastFromDeparture(Cards.Permanent leaving) => Printed ?? 0;

    internal virtual string? ResolutionManaWords(int basis, int targetSlot) =>
        basis == 0 && CountQuantityFamily.CountedWords(this) is { } words ? CounterManaWords.Where + words : null;

    internal virtual int? ForecastResolutionAmount(Players.Player caster, Cards.ICard casting, Spells.ISpell target, int? announcedX) =>
        CanReadForPlayer && casting is Cards.Card card ? ForCast(caster, card) : null;

    /// <summary>The number as the instruction resolves.</summary>
    internal abstract int Evaluate(EffectContext context);

    internal virtual int ForLifeChange(LibraryTakeProbe probe) => Printed ?? Evaluate(probe.Context());

    /// <summary>CR 614.12. Read this number from the position before the entry move commits.</summary>
    internal virtual int OnEntry(Effects.ZoneMoveIntent entry, Cards.Permanent source, Players.Player you) =>
        OnSource(source, you);

    internal virtual int OnSource(Cards.Permanent source, Players.Player you) => Printed ?? For(you);

    internal virtual bool NeedsCastValues => false;

    // CR 601.2h. A quantity may read how the cost was paid.
    internal virtual Payments.PaymentPreference? PaymentWish => null;

    /// <summary>A division sets its total at announcement (CR 601.2d). Null for quantities available only at resolution.</summary>
    internal virtual DamageDivisionSpec? DivideAtAnnouncement(int targetSlot) => null;

    internal virtual TriggerOffer EventAmountOffer => TriggerOffer.None;

    /// <summary>Whether this number is the amount the firing carries, "that much" (CR 603.2, 608.2h), so that with no
    /// amount there is no number to read.</summary>
    internal bool ReadsFiringAmount => (EventAmountOffer & TriggerOffer.Amount) != 0;

    /// <summary>Whether the number of the cast <paramref name="probe"/> describes would be above zero now; true for a
    /// number that cannot be known before the spell resolves.</summary>
    internal virtual bool AboveZero(SpellEmptinessProbe probe) => Printed is not { } printed || printed > 0;

    /// <summary>This as C#, for a generated definition (#6076); null when it has no spelling there.</summary>
    internal virtual string? SourceIn(DefinitionSourceWriter writer) => null;

    /// <summary>The number for <paramref name="you"/> where no instruction is resolving: a target phrase's
    /// bound, read as the targets are chosen (CR 601.2c) and again as the ability resolves (CR 608.2b).
    /// Only a number counted for a player has one.</summary>
    internal virtual bool CanReadForPlayer => false;

    /// <summary>A live filter for a printed threshold that can be checked without an instruction resolving.</summary>
    internal virtual ObjectFilter AtLeastForPlayer(int minimum) =>
        throw new NotSupportedException("This count has no live player filter.");

    // CR 601.2a, 601.2f: the proposed spell is already absent from its old zone.
    internal virtual int ForCast(Players.Player you, Cards.Card spell) => For(you);

    internal virtual int For(Players.Player you) =>
        throw new NotSupportedException($"{GetType().Name} is not a number counted for a player.");
}
