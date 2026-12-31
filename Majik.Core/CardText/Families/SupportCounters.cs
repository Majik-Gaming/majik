using System.Globalization;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.41a: support uses the same placement and target slot. Only a permanent's support excludes its source.</summary>
internal static class SupportCounters
{
    internal const string Prefix = "support ";

    internal static EffectDef.PutCounters? Read(Phrase phrase, IGrammar grammar)
    {
        var number = phrase.Text.AsSpan(Prefix.Length);
        var other = IsPermanent(phrase);
        var spec = number.SequenceEqual("X")
            ? phrase.Card?.ManaCost?.Contains("{X}", StringComparison.Ordinal) == true ? AnnouncedTarget(other) : null
            : FixedTarget(number, other, phrase, grammar);
        if (spec is null) return null;
        return new(new Affected.Target(grammar.DeclareTarget(spec), Distributive: true),
            CounterType.PlusOnePlusOne, 1, IsSupport: true);
    }

    private static TargetSpec? FixedTarget(ReadOnlySpan<char> number, bool other, Phrase phrase, IGrammar grammar) =>
        int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var count)
        && number.SequenceEqual(DefinitionLiterals.Number(count)) && TargetWording(count, other) is { } wording
            ? grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = wording }) : null;

    internal static bool IsAnnouncedTarget(TargetSpec target) =>
        target.MaximumQuantity is QuantityDef.X && target == AnnouncedTarget(target.Rules.NotItsSource);

    private static TargetSpec AnnouncedTarget(bool other) => TargetSpec.CreaturePermanent.UpTo(QuantityDef.AnnouncedX) with
    {
        Description = other ? "up to X other target creatures" : "up to X target creatures",
        Rules = new(NotItsSource: other),
    };

    internal static string Render(EffectDef.PutCounters put, IRenderer renderer)
    {
        if (put is { Count: 1, Who: Affected.Target { Distributive: true, JoinedSource: null } who }
            && put.Counter == CounterType.PlusOnePlusOne)
        {
            var target = renderer.Target(who.Slot);
            if (IsAnnouncedTarget(target)) return Prefix + "X";
            if (TargetWording(target.Max, target.Rules.NotItsSource) == TargetPhraseFamily.Print(target))
                return Prefix + DefinitionLiterals.Number(target.Max);
        }
        throw new InvalidOperationException("Support requires one bounded creature target slot.");
    }

    private static bool IsPermanent(Phrase phrase) =>
        phrase.Card is not { } card || !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery");

    private static string? TargetWording(int count, bool other) => TargetPhraseFamily.NumberWord(count) is { } number
        ? $"up to {number}{(other ? " other" : "")} target {(count == 1 ? "creature" : "creatures")}" : null;
}
