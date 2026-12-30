using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>Printed activation windows, use limits and conditions supported by the activated frame. The clauses of the sentence
/// are joined by "and only", the condition as "if <i>words</i>" first or last: "Activate only if X and only as a sorcery",
/// "Activate only as a sorcery and only once each turn and only if X". The window comes before the limit.</summary>
internal static class ActivationRestrictionText
{
    internal const string IfPrefix = "if ";

    internal const string Prefix = "Activate only ";
    internal const string AsSorcery = "as a sorcery";
    internal const string OnceEachTurn = "once each turn";
    internal const string DuringYourTurn = "during your turn";
    internal const string AndOnly = " and only ";

    internal static TimingDef? Read(string rider) => rider switch
    {
        AsSorcery => TimingDef.Sorcery,
        OnceEachTurn => TimingDef.OncePerTurn,
        DuringYourTurn => TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.None),
        AsSorcery + AndOnly + OnceEachTurn => TimingDef.Of(ActivationWindow.Sorcery, ActivationLimit.OnceEachTurn),
        DuringYourTurn + AndOnly + OnceEachTurn => TimingDef.Of(ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn),
        _ => null,
    };

    /// <summary>The window and the limit, and a condition the printed way when the sentence has one (CR 602.5b). The condition's words
    /// are read by the condition families, and kept only if they print back as they were (<see cref="ConditionPhrases.Condition"/>).
    /// A sentence with a clause it does not read, a clause twice, or the condition between the others is not read.</summary>
    internal static TimingDef? Read(string rider, CardEntity? card)
    {
        var clauses = rider.Split(AndOnly);
        var at = Array.FindIndex(clauses, clause => clause.StartsWith(IfPrefix, StringComparison.Ordinal));
        if (at < 0) return Read(rider);
        if (at != 0 && at != clauses.Length - 1) return null;
        var rest = string.Join(AndOnly, clauses.Where((_, i) => i != at));
        if (rest.Contains(IfPrefix, StringComparison.Ordinal)) return null;
        var plain = rest.Length == 0 ? TimingDef.AnyTime : Read(rest);
        if (plain is null || ConditionPhrases.Condition(clauses[at][IfPrefix.Length..], card, asActivationRestriction: true)
            is not { } condition) return null;
        return TimingDef.Of(plain.Window, plain.Limit, condition, conditionFirst: at == 0);
    }

    /// <summary>The sentence a timing prints as. A condition is printed by <paramref name="renderer"/> and no sentence is made without one.</summary>
    internal static string Print(TimingDef timing, IRenderer renderer)
    {
        if (timing.If is not { } condition) return Print(timing);
        var words = renderer.Render(NodeKind.Condition, condition);
        var clause = IfPrefix + char.ToLowerInvariant(words[0]) + words[1..];
        var others = Print(TimingDef.Of(timing.Window, timing.Limit)) is { Length: > 0 } rest ? rest[Prefix.Length..^1] : null;
        var clauses = others is null ? new[] { clause } : timing.ConditionFirst ? [clause, others] : [others, clause];
        return Prefix + string.Join(AndOnly, clauses) + ".";
    }

    internal static string Print(TimingDef timing) => timing.If is not null
        ? throw new InvalidOperationException("A timing with a condition is printed by the renderer that prints the condition.")
        : (timing.Window, timing.Limit) switch
    {
        (ActivationWindow.AnyTime, ActivationLimit.None) => "",
        (ActivationWindow.AnyTime, ActivationLimit.OnceEachTurn) => Prefix + OnceEachTurn + ".",
        (ActivationWindow.Sorcery, ActivationLimit.None) => Prefix + AsSorcery + ".",
        (ActivationWindow.Sorcery, ActivationLimit.OnceEachTurn) => Prefix + AsSorcery + AndOnly + OnceEachTurn + ".",
        (ActivationWindow.YourTurn, ActivationLimit.None) => Prefix + DuringYourTurn + ".",
        (ActivationWindow.YourTurn, ActivationLimit.OnceEachTurn) => Prefix + DuringYourTurn + AndOnly + OnceEachTurn + ".",
        _ => throw new ArgumentOutOfRangeException(nameof(timing)),
    };

    internal static bool IsRestricted(string line) => line.Contains(". " + Prefix, StringComparison.Ordinal);

    internal static string? Source(TimingDef timing, DefinitionSourceWriter writer)
    {
        if (timing.If is not { } condition)
            return timing == TimingDef.AnyTime ? "TimingDef.AnyTime"
                : timing == TimingDef.Sorcery ? "TimingDef.Sorcery"
                : timing == TimingDef.OncePerTurn ? "TimingDef.OncePerTurn"
                : $"TimingDef.Of(ActivationWindow.{timing.Window}, ActivationLimit.{timing.Limit})";
        return writer.Condition(condition) is { } words
            ? $"TimingDef.Of(ActivationWindow.{timing.Window}, ActivationLimit.{timing.Limit}, {words}"
                + (timing.ConditionFirst ? ", conditionFirst: true)" : ")")
            : null;
    }
}
