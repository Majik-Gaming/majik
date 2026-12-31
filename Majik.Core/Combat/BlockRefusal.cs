using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Combat;

/// <summary>
/// CR 509.1a, 509.1b — what forbids a creature from blocking another: a fixed reason, or the restriction between the two
/// (<see cref="RuleChange.ForbidsBlock"/>) as the effect that holds it. An offer asks this for every pair and writes nothing
/// for the pairs it leaves out; the words are written by <see cref="Describe"/> only when a refusal is reported.
/// </summary>
internal readonly record struct BlockRefusal(string? Text = null, ContinuousEffect? Rule = null, Landwalk? Walk = null)
{
    /// <summary>The refusal in words, for the player or the log: for a restriction, whose it is and what it says, naming the
    /// threshold or group it reads. It names the creatures by what a player can see of them (a face-down creature as such).</summary>
    public string Describe(Permanent blocker, Permanent attacker)
    {
        if (Walk is { } walk)
            return $"attacker has {walk.Marker.ToLowerInvariant()} and the defending player controls a {walk.Subtypes[0]} (CR 702.14c)";
        if (Rule is not IDefinedEffect data || DefinedEffects.RuleOf(Rule) is not RuleChange.ForbidsBlock rule)
            return Text ?? string.Empty;
        var subject = rule.Affected == BlockSide.Attacker ? attacker : blocker;
        var source = data.Anchor;
        var words = rule.Affected switch
        {
            // CR 508.5, 509.1b. A condition about the players of the proposed pair says nothing about the other creature.
            BlockSide.Attacker when LiveDefinition.ReadsDefendingPlayer(rule.Other) =>
                $"{Seen(subject)} can't be blocked by {Seen(blocker)} under the condition it prints",
            BlockSide.Blocker when LiveDefinition.ReadsDefendingPlayer(rule.Other) =>
                $"{Seen(subject)} can't block {Seen(attacker)} under the condition it prints",
            BlockSide.Attacker when rule.Other is ObjectFilter.Not except =>
                $"{Seen(subject)} can't be blocked except by a creature that {Clause(except.A)}",
            BlockSide.Attacker => $"{Seen(subject)} can't be blocked by a creature that {Clause(rule.Other)}",
            _ => $"{Seen(subject)} can't block a creature that {Clause(rule.Other)}",
        };
        return source is not null && !ReferenceEquals(source, subject) ? $"{words} (from {Seen(source)})" : words;
    }

    /// <summary>A creature as the other players can see it: a face-down one is not named (CR 708.2a).</summary>
    internal static string Seen(Permanent permanent) => permanent.IsFaceDown ? "a face-down creature" : permanent.Name;

    internal const string Unworded = "matches it";

    /// <summary>The filter as what a creature is or has: "has power 2 or less", "is black", "is a Wall".</summary>
    internal static string Clause(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And { A: ObjectFilter.HasCardType { Type: Cards.Types.CardType.Creature }, B: var rest } => Clause(rest),
        ObjectFilter.And and => $"{Clause(and.A)} and {Clause(and.B)}",
        ObjectFilter.Or or => $"{Clause(or.A)} or {Clause(or.B)}",
        ObjectFilter.Not { A: ObjectFilter.IsTappedNow } => "is untapped",
        ObjectFilter.Not not => $"is not one that {Clause(not.A)}",
        ObjectFilter.PowerCompared power => $"has power {power.Value} or {(power.AtLeast ? "greater" : "less")}",
        ObjectFilter.ToughnessCompared tough => $"has toughness {tough.Value} or {(tough.AtLeast ? "greater" : "less")}",
        ObjectFilter.LowerPowerThanSource => "has less power than it",
        ObjectFilter.HigherPowerThanSource => "has greater power than it",
        ObjectFilter.HasColor color => $"is {color.Color.ToString().ToLowerInvariant()}",
        ObjectFilter.WithKeyword keyword => $"has {keyword.Keyword.ToLowerInvariant()}",
        ObjectFilter.HasCardType type => $"is {(type.Type.ToString() is [var first, ..] && "AEIOU".Contains(first) ? "an" : "a")} {type.Type.ToString().ToLowerInvariant()}",
        ObjectFilter.HasCardSubtype subtype => $"is {(subtype.Subtype.ToString()[0] is 'A' or 'E' or 'I' or 'O' or 'U' ? "an" : "a")} {subtype.Subtype}",
        ObjectFilter.HasCardSupertype supertype => $"is {supertype.Supertype.ToString().ToLowerInvariant()}",
        ObjectFilter.IsAToken => "is a token",
        ObjectFilter.IsTappedNow => "is tapped",
        ObjectFilter.ExactPt size => $"is {size.Power}/{size.Toughness}",
        ObjectFilter.WithAttached attached => $"has an attached permanent that {Clause(attached.Attachment)}",
        ObjectFilter.AnyObject => "is any creature",
        _ => Unworded,
    };
}
