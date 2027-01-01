using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    // CR 508.1c-d, 509.1b, 613.11. The subject and the sentence's other parts do not change the rule.
    internal static ImmutableArray<(string Singular, string Plural, Seq<RuleChange> Changes)> CombatWords { get; } =
    [
        ("can't attack", "can't attack", Seq.Of<RuleChange>(new RuleChange.CantAttack())),
        ("can't block", "can't block", Seq.Of<RuleChange>(new RuleChange.CantBlock())),
        ("can't attack or block", "can't attack or block", Seq.Of<RuleChange>(new RuleChange.CantAttack(), new RuleChange.CantBlock())),
        ("can't be blocked", "can't be blocked", Seq.Of<RuleChange>(new RuleChange.CantBeBlocked())),
        ("can't be blocked by more than one creature", "can't be blocked by more than one creature", Seq.Of<RuleChange>(new RuleChange.MaxBlockers(1))),
        ("attacks each combat if able", "attack each combat if able", Seq.Of<RuleChange>(new RuleChange.MustAttack())),
        ("can attack as though it didn't have defender", "can attack as though they didn't have defender", Seq.Of<RuleChange>(new RuleChange.AttacksAsThoughNoDefender())),
    ];

    internal static Seq<RuleChange> ReadCombatRule(string words, bool plural = false)
    {
        foreach (var row in CombatWords)
            if (words == (plural ? row.Plural : row.Singular)) return row.Changes;

        var (prefix, side, except) = words.StartsWith("can't be blocked except by ", StringComparison.Ordinal)
            ? ("can't be blocked except by ", BlockSide.Attacker, true)
            : words.StartsWith("can't be blocked by ", StringComparison.Ordinal) ? ("can't be blocked by ", BlockSide.Attacker, false)
            : words.StartsWith("can't block ", StringComparison.Ordinal) ? ("can't block ", BlockSide.Blocker, false)
            : ("", BlockSide.Attacker, false);
        if (prefix.Length == 0 || BlockingPairFamily.DeclarationGroup(words[prefix.Length..]) is not { } other
            || !LiveDefinition.Supports(other)) return default;
        return Seq.Of<RuleChange>(new RuleChange.ForbidsBlock(side, except ? !other : other));
    }

    internal static string? CombatSource(RuleChange rule, DefinitionSourceWriter writer) => rule switch
    {
        RuleChange.CantActivate(var excludesMana) => $"new RuleChange.CantActivate({(excludesMana ? "true" : "false")})",
        RuleChange.CantCrew => "new RuleChange.CantCrew()",
        RuleChange.CantUntapDuringStep { When: null } => "new RuleChange.CantUntapDuringStep()",
        RuleChange.MaxBlockers { Count: 1 } => "new RuleChange.MaxBlockers(1)",
        RuleChange.RequireBlock(var side, null, null) => $"new RuleChange.RequireBlock(BlockSide.{side})",
        RuleChange.RequireBlock(var side, null, { } noun) when writer.Filter(noun) is { } filter =>
            $"new RuleChange.RequireBlock(BlockSide.{side}, Filter: {filter})",
        RuleChange.ForbidsBlock(var side, var other) when writer.Filter(other) is { } filter =>
            $"new RuleChange.ForbidsBlock(BlockSide.{side}, {filter})",
        _ when CombatWords.Any(row => row.Changes.Contains(rule)) => $"new RuleChange.{rule.GetType().Name}()",
        _ => null,
    };

    internal static ObjectFilter? ReadDeclarationCondition(string words, CardEntity? card)
    {
        if ((ReadModifiedSource(words, card) ?? ReadCondition(words, card)) is { } condition
            && LiveDefinition.SupportsStatic(condition.AsFilter())) return condition.AsFilter();
        var power = words.IndexOf("'s power is ", StringComparison.Ordinal);
        if (power > 0 && IsSource(words[..power], card)) words = "its power is " + words[(power + "'s power is ".Length)..];
        if (words.StartsWith("its power is ", StringComparison.Ordinal))
            return new PowerIsFamily().Read(new Phrase(SliceInfo.Sentence(words), card), Grammar.Engine.Start(card))?.AsFilter();
        if (words == "this creature has a counter on it") return ObjectFilter.HasCounters();
        if (words == "this creature is enchanted or equipped")
            return ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Aura))
                | ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Equipment));
        return ReadDeclarationCounters(words, card)?.AsFilter() ?? ReadDeclarationCount(words);
    }

    internal static ConditionDef? ReadDeclarationCounters(string words, CardEntity? card)
    {
        var at = words.IndexOf(" has ", StringComparison.Ordinal);
        if (at <= 0 || !IsSource(words[..at], card) || !words.EndsWith(" counters on it", StringComparison.Ordinal))
            return null;
        var grammar = Grammar.Engine.Start(card);
        var printed = "It" + words[at..];
        var family = new ItHasCountersFamily();
        var condition = family.Read(new Phrase(printed, card) { AsStep = true }, grammar);
        return condition is not null && family.Render(condition, grammar) == printed ? condition : null;
    }
}
