using Majik.Core.CardData;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.12, 701.9. The discard and its qualifying words belong to the creator; the
/// instruction after the comma belongs to the separate trigger and declares its own targets.</summary>
internal static class DiscardReflexiveRow
{
    internal const string Start = "When you discard ";
    private const string Join = " this way, ";
    private const string Draw = "draw ";
    private const string ThenDiscard = ", then discard a card";
    private const string ThenMayDiscard = ", then you may discard a card";
    private const string DiscardThenDraw = "discard a card, then draw ";
    private const string DiscardedValueDamage = "damage equal to that card's mana value to ";
    private const string Mill = "target player mills cards equal to its mana value";
    private static readonly ObjectFilter Nonland = !ObjectFilter.Is(CardType.Land);
    private static readonly RestrictCombatEffectFamily Restriction = new();

    internal static EffectDef? ReadInstructions(string text, CardEntity? card)
    {
        var split = text.IndexOf(". " + Start, StringComparison.Ordinal);
        if (split < 0) return null;
        var first = text[..split];
        var second = text[(split + 2)..] + ".";
        if (first.StartsWith(DiscardThenDraw, StringComparison.Ordinal)
            && CardCount.Read(first.AsSpan(DiscardThenDraw.Length)) is { } after)
            return Read(second, new EffectDef.Discard(1), card, new EffectDef.Draw(QuantityDef.Of(after)));

        if (!first.StartsWith(Draw, StringComparison.Ordinal)) return null;
        var may = first.EndsWith(ThenMayDiscard, StringComparison.Ordinal);
        var joined = may ? ThenMayDiscard : ThenDiscard;
        if (!first.EndsWith(joined, StringComparison.Ordinal) || first.Length <= Draw.Length + joined.Length
            || CardCount.Read(first.AsSpan(Draw.Length, first.Length - Draw.Length - joined.Length)) is not { } count)
            return null;
        return Read(second, new EffectDef.Discard(1) { UpTo = may }, card) is { } reflexive
            ? new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(QuantityDef.Of(count)), reflexive))
            : null;
    }

    internal static string? PrintInstructions(EffectDef effect)
    {
        if (effect is EffectDef.WhenYouDo
            {
                Action: EffectDef.Discard { UpTo: false },
                Continuation: EffectDef.Draw { Count: QuantityDef.Fixed after },
            } discard && CardCount.Words(after.Value) is { } drawn && Print(discard) is { } whenDiscarded)
            return DiscardThenDraw + drawn + ". " + whenDiscarded[..^1];

        return effect is EffectDef.Sequence
        {
            Steps: [EffectDef.Draw { Count: QuantityDef.Fixed count }, EffectDef.WhenYouDo { Continuation: null } reflexive],
        } && CardCount.Words(count.Value) is { } cards && Print(reflexive) is { } clause
            ? Draw + cards + (((EffectDef.Discard)reflexive.Action).UpTo ? ThenMayDiscard : ThenDiscard) + ". " + clause[..^1]
            : null;
    }

    internal static EffectDef.WhenYouDo? Read(string text, EffectDef.Discard action, CardEntity? card = null,
        EffectDef? continuation = null)
    {
        if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var join = text.IndexOf(Join, Start.Length, StringComparison.Ordinal);
        if (join < 0) return null;
        var words = text[Start.Length..join];
        var kind = words == "a nonland card" ? Nonland : DiscardKind.Read(words);
        if (kind is null && words != "a card") return null;

        var body = text[(join + Join.Length)..^1];
        var session = Grammar.Engine.Start(card);
        var phrase = new Phrase(body, card);
        var effect = (EffectDef?)PutCountersEffectFamily.ReadReflexive(phrase, session)
            ?? (EffectDef?)Restriction.Read(phrase, session)
            ?? ReadDamage(phrase, session)
            ?? ReadMill(body, session);
        if (effect is null) return null;
        var trigger = new TriggeredAbilityDef(new TriggerDef.Reflexive(), effect, new Seq<TargetSpec>(session.Targets));
        var result = new EffectDef.WhenYouDo(action, new ActionResultCondition(kind), trigger, continuation);
        return Print(result) == text ? result : null;
    }

    private static EffectDef? ReadMill(string body, Grammar.Session session) => body == Mill
        ? new EffectDef.MillTarget(new Affected.Target(session.DeclareTarget(TargetSpec.Player())),
            new QuantityDef.DiscardedCardManaValue()) : null;

    private static EffectDef? ReadDamage(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        var at = text.IndexOf(SourceDamagePhrase.Deals + DiscardedValueDamage, StringComparison.Ordinal);
        if (at > 0)
            return Damage(phrase, session, text[..at], new QuantityDef.DiscardedCardManaValue(),
                text[(at + SourceDamagePhrase.Deals.Length + DiscardedValueDamage.Length)..]);
        return SourceDamagePhrase.Read(text) is { Amount: QuantityDef.Fixed } fixedAmount
            ? Damage(phrase, session, fixedAmount.Source, fixedAmount.Amount, fixedAmount.Recipient) : null;
    }

    private static EffectDef? Damage(Phrase phrase, Grammar.Session session, string source, QuantityDef amount, string recipient)
    {
        if (!SelfReference.IsWholeReference(source, phrase.Card)) return null;
        if (recipient == "each opponent")
            return new EffectDef.DealDamage(DamagedPlayers.Opponents, amount) { PrintedSource = source };
        return SourceDamagePhrase.TargetOf(recipient, phrase.Card, session, upToOne: false) is { } target
            ? new EffectDef.DealDamage(new Affected.Target(session.DeclareTarget(target)), amount) { PrintedSource = source }
            : null;
    }

    internal static string? Print(EffectDef.WhenYouDo node)
    {
        if (node.Action is not EffectDef.Discard { Count: 1, UnlessKind: null } || Body(node.Then) is not { } body)
            return null;
        var words = node.Condition.CardKind switch
        {
            null => "a card",
            var kind when kind == Nonland => "a nonland card",
            var kind => DiscardKind.Words(kind),
        };
        return words is null ? null : Start + words + Join + body + ".";
    }

    private static string? Body(TriggeredAbilityDef trigger)
    {
        if (trigger != new TriggeredAbilityDef(new TriggerDef.Reflexive(), trigger.Effect, trigger.Targets)) return null;
        if (trigger.Effect is EffectDef.DealDamage { PrintedSource: { } source, Dealer: null } damage)
        {
            var receiver = damage.Players switch
            {
                DamagedPlayers.Opponents when damage.Recipient is null && trigger.Targets.Count == 0 => "each opponent",
                DamagedPlayers.None when damage.Recipient is Affected.Target { Slot: 0 } && trigger.Targets is [var one]
                    => one.Description,
                _ => null,
            };
            if (receiver is null) return null;
            return damage.Amount is QuantityDef.DiscardedCardManaValue
                ? source + SourceDamagePhrase.Deals + DiscardedValueDamage + receiver
                : SourceDamagePhrase.Print(source, damage.Amount, receiver);
        }
        if (trigger.Targets is not [var target]) return null;
        if (trigger.Effect is EffectDef.MillTarget { Who.Slot: 0, Count: QuantityDef.DiscardedCardManaValue }
            && target == TargetSpec.Player()) return Mill;
        if (!PutCountersEffectFamily.IsNamedCounterTarget(target with { Min = 1 })) return null;
        if (trigger.Effect is EffectDef.PutCounters { Who: Affected.Target { Slot: 0, Distributive: false } } put
            && PutCountersEffectFamily.PrintCounter(put.Counter, put.Count, onSource: true) is { } words)
            return $"put {words} on {TargetPhraseFamily.Print(target)}";
        if (trigger.Effect is EffectDef.RestrictCombat { Who: Affected.Target { Slot: 0 }, Duration: null } restriction)
        {
            var session = Grammar.Engine.Start();
            session.UseTargets([target]);
            return Restriction.Render(restriction, session);
        }
        return null;
    }
}
