using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[source] deals N or X damage to [recipient]" (CR 120.1, 120.7), as activated and triggered abilities print it. The
/// caller decides which source words, X and recipients its frame allows.
/// </summary>
internal static class SourceDamagePhrase
{
    internal const string Deals = " deals ";

    /// <summary>The verb after "have": "have it deal 2 damage".</summary>
    internal const string Deal = " deal ";

    internal const string To = " damage to ";
    internal const string AnnouncedX = FixedDamagePhrase.AnnouncedX;
    private const string ThatMuch = "that much";
    private const string AnyTarget = "any target";
    private const string ExceptSubtype = "any target that isn't a ";
    internal const string ObjectDamage = "damage equal to ";
    private const string ToRecipient = " to ";

    internal static (string Source, QuantityDef Amount, string Recipient)? Read(
        string text, string verb = Deals, bool sourcePower = false,
        CardEntity? card = null, int? targetSlot = null, bool triggeringPossessive = false,
        TriggerAmountKind eventAmount = TriggerAmountKind.None)
    {
        var at = text.IndexOf(To, StringComparison.Ordinal);
        if (at <= 0)
        {
            if (!sourcePower) return null;
            var splitAt = text.IndexOf(verb + ObjectDamage, StringComparison.Ordinal);
            if (splitAt <= 0) return null;
            var from = splitAt + verb.Length + ObjectDamage.Length;
            var to = text.IndexOf(ToRecipient, from, StringComparison.Ordinal);
            return to > from && ObjectAmountWords.Read(text[from..to], card, targetSlot, triggeringPossessive) is { } value
                ? (text[..splitAt], value, text[(to + ToRecipient.Length)..]) : null;
        }
        var head = text[..at];
        var split = head.LastIndexOf(verb, StringComparison.Ordinal);
        return split > 0 && AmountOf(head[(split + verb.Length)..], eventAmount) is { } amount
            ? (head[..split], amount, text[(at + To.Length)..])
            : null;
    }

    /// <summary>The words <see cref="Read"/> reads, or null for an amount it does not.</summary>
    internal static string? Print(string source, QuantityDef amount, string recipient, bool sourcePower = false,
        bool eventDamage = false, bool triggeringPossessive = false) =>
        sourcePower && ObjectAmountWords.Print(amount, triggeringPossessive) is { } words
            ? source + Deals + ObjectDamage + words + ToRecipient + recipient
        : eventDamage && QuantityDef.TriggeringEventAmount.IsDamage(amount) ? source + Deals + ThatMuch + To + recipient
        : IsRead(amount)
            ? source + Deals + (amount is QuantityDef.Fixed number ? DefinitionLiterals.Number(number.Value) : AnnouncedX)
                + To + recipient
            : null;

    /// <summary>A positive number or the announced X (CR 107.3a, 107.3m).</summary>
    internal static bool IsRead(QuantityDef amount, bool sourcePower = false, bool eventDamage = false) =>
        amount == QuantityDef.AnnouncedX || amount is QuantityDef.Fixed { Value: > 0 }
        || sourcePower && ObjectAmountWords.Print(amount) is not null || eventDamage && QuantityDef.TriggeringEventAmount.IsDamage(amount);

    /// <summary>The target the recipient's words name, when damage can be dealt to it.</summary>
    /// <param name="recipient">The words after "damage to".</param>
    /// <param name="card">The card that prints them.</param>
    /// <param name="grammar">Reads a target phrase.</param>
    /// <param name="upToOne">Whether the frame also allows "up to one target" (CR 115.6).</param>
    internal static TargetSpec? TargetOf(string recipient, CardEntity? card, IGrammar grammar, bool upToOne)
    {
        var target = recipient == AnyTarget ? TargetSpec.AnyTarget()
            : recipient.StartsWith(ExceptSubtype, StringComparison.Ordinal)
                && CreatureTypes.ToSubtype(recipient[ExceptSubtype.Length..]) is { } excluded
                && CreatureTypes.IsCreatureType(excluded) && TargetSpec.AnyTargetExcept(excluded).Description == recipient ? TargetSpec.AnyTargetExcept(excluded)
            : grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(recipient, card));
        return target is not null && IsDamageable(target, upToOne) ? target : null;
    }

    /// <summary>One target that damage can be dealt to (CR 115.4, 120.1): "any target", a player or opponent, or a
    /// battlefield phrase about creatures and planeswalkers. A phrase with another rule or more targets has no game.</summary>
    internal static bool IsDamageable(TargetSpec target, bool upToOne) =>
        MayBeAPlayer(target)
        || target is
        {
            Max: 1, Rules: { DistinctFromRequest: null, ControlledByRequest: null },
            Filter: ZoneSelector { Zone: ZoneType.Battlefield },
        } && (target.Min == 1 || upToOne && target.Min == 0)
            && (target.Description.Contains("creature", StringComparison.Ordinal)
                || target.Description.Contains("planeswalker", StringComparison.Ordinal));

    /// <summary>Whether the words may name a player (CR 115.4): "any target", or a player or opponent.</summary>
    internal static bool MayBeAPlayer(TargetSpec target) =>
        target == TargetSpec.AnyTarget() || target == TargetSpec.Player() || target == TargetSpec.Opponent()
        || target == TargetSpec.PlayerOrPlaneswalker() || target == TargetSpec.OpponentOrPlaneswalker()
        || target.Filter is DamageTargetExceptSelector(var excluded) && target == TargetSpec.AnyTargetExcept(excluded);

    // The printed number, announced X, or the amount supplied by the combat event.
    private static QuantityDef? AmountOf(string number, TriggerAmountKind eventAmount) =>
        number == ThatMuch ? QuantityDef.TriggeringEventAmount.DamageOf(eventAmount)
        : number == AnnouncedX ? QuantityDef.AnnouncedX
        : int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
            && number == DefinitionLiterals.Number(value) ? QuantityDef.Of(value)
        : null;
}
