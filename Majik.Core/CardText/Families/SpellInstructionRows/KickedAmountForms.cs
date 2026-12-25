using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Short forms of a replacing instruction (CR 608.2c, 702.33e). Supply the subject or recipient from
/// the first instruction, then require the same targets (CR 601.2c, 608.2b). Only the announced spell is executed.</summary>
internal static class KickedAmountForms
{
    private const string Deal = "it deals ";

    internal static SpellDef? Read(SpellDef printed, string first, string rest, CardEntity face)
    {
        var changed = rest.StartsWith(Deal, StringComparison.Ordinal) ? Damage(printed, first, rest, face)
            : rest.StartsWith("create ", StringComparison.Ordinal) ? Tokens(printed, first, rest)
            : Pump(printed, first, rest, face);
        return changed?.Targets == printed.Targets ? changed : null;
    }

    private static SpellDef? Damage(SpellDef printed, string first, string rest, CardEntity face)
    {
        const string to = " damage to ";
        if (printed.Effect is not EffectDef.DealDamage { Dealer: null, Amount: QuantityDef.Fixed }) return null;
        var at = first.IndexOf(to, StringComparison.Ordinal);
        if (at < 0) return null;
        var recipient = first[(at + to.Length)..];
        if (FixedDamagePhrase.Read(first + ".", recipient) is not { } basis) return null;
        var end = recipient switch
        {
            "any target" => " damage",
            "target creature" => rest.EndsWith(" damage", StringComparison.Ordinal) ? " damage" : " damage to that creature",
            _ when recipient.StartsWith("each ", StringComparison.Ordinal) => to + recipient,
            _ => null,
        };
        if (end is null || !rest.EndsWith(end, StringComparison.Ordinal) || rest.Length <= Deal.Length + end.Length) return null;
        var amount = rest[Deal.Length..^end.Length];
        if (!FixedDamagePhrase.IsDigits(amount)) return null;
        var full = FixedDamagePhrase.Print(basis.Source, amount, recipient);
        return KickedSpellRow.Half(full[..^1], face)?.Spell is { Effect: EffectDef.DealDamage
            { Amount: QuantityDef.Fixed n } } spell && $"{Deal}{DefinitionLiterals.Number(n.Value)}{end}" == rest
            ? spell : null;
    }

    private static SpellDef? Pump(SpellDef printed, string first, string rest, CardEntity face)
    {
        if (printed.Effect is not EffectDef.ModifyPt basis) return null;
        const string single = "target creature gets ";
        const string group = "creatures you control get ";
        var (subject, reference) = first.StartsWith(single, StringComparison.Ordinal) ? (single, "that creature gets ")
            : first.StartsWith(group, StringComparison.Ordinal) ? (group,
                rest.StartsWith(group, StringComparison.Ordinal) ? group : "those creatures get ")
            : ("", "");
        if (subject.Length == 0 || !rest.StartsWith(reference, StringComparison.Ordinal)) return null;
        var full = subject + rest[reference.Length..];
        // The grammar also reads combined changes (including multiple keywords) in one session, so the grant
        // and the change refer to the same creature or group (CR 611.2c, 613.1f, 613.4c).
        var session = Grammar.Engine.Start(face);
        if (session.Read<EffectDef>(NodeKind.Effect, new Phrase(full, face)) is not { } effect
            || TurnChangeRows.Of(effect) is not { } change || change.Who != basis.Who
            || session.Render(NodeKind.Effect, effect) != full) return null;
        return new SpellDef(new Seq<TargetSpec>(session.Targets), effect);
    }

    private static SpellDef? Tokens(SpellDef printed, string first, string rest)
    {
        if (rest.Split(' ') is not ["create", var word, "of", "those", "tokens"]) return null;
        var count = Array.IndexOf(KeywordActionLineFamily.Words, word);
        if (count < 2 || $"create {KeywordActionLineFamily.Words[count]} of those tokens" != rest) return null;
        var n = new QuantityDef.Fixed(count);
        // The first half has already read the token or copy through its own row. "Those" changes only the
        // quantity, retaining the copied object and any exceptions (CR 707.2, 707.9).
        if (first.StartsWith(TokenCopyPhrase.Start, StringComparison.Ordinal))
            return printed.Effect is EffectDef.CreateTokenCopies copy && TokenCopyPhrase.Accepts(printed)
                ? new SpellDef(printed.Targets, copy with { Count = n }) : null;
        if (printed.Effect is not EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed } tokens) return null;
        var group = tokens with { Count = n };
        return CreatureTokenEffectFamily.CanWrite(group) ? new SpellDef(printed.Targets, group) : null;
    }
}
