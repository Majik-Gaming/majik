using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>The objects supplied by the base instruction are in scope for its kicked sentence (CR 608.2c).
/// An expanded reference is read by the ordinary instruction reader, and then uses the original target slot.</summary>
internal static partial class KickedReferences
{
    [GeneratedRegex(@"\b(?:that (?:player|artifact|creature|permanent|spell|card)|each of those creatures|those creatures|they)\b")]
    private static partial Regex Reference();

    [GeneratedRegex(@"\b(?:get|gets|gain|gains) ")]
    private static partial Regex TurnChangeVerb();

    internal static (string Words, bool ReusesTargets, bool SharesGroup, bool AnotherTarget, bool NamesSource)? Expand(
        string first, SpellDef basis, string rider, CardEntity face)
    {
        var source = rider.StartsWith("it deals ", StringComparison.Ordinal);
        var words = source ? face.Name + rider[2..] : rider;
        if (basis.Effect is EffectDef.ReturnFromGraveyard && words == "put that card onto the battlefield tapped")
            words = "return that card to the battlefield tapped";
        // The shortened damage sentence omits the same recipient after the new amount.
        if ((source || words.StartsWith(face.Name + " deals ", StringComparison.Ordinal))
            && words.EndsWith(" damage", StringComparison.Ordinal)
            && first.LastIndexOf(" damage to ", StringComparison.Ordinal) is var at and >= 0)
            words += first[(at + " damage".Length)..];

        const string permanentOrPlayer = "that permanent or player";
        if (basis.Targets is [var any] && any == TargetSpec.AnyTarget()
            && (words.Contains(" damage to " + permanentOrPlayer, StringComparison.Ordinal)
                || words.Contains(" be dealt to " + permanentOrPlayer, StringComparison.Ordinal)))
        {
            words = words.Replace(permanentOrPlayer, any.Description, StringComparison.Ordinal);
            return Reference().IsMatch(words) ? null : (words, true, false, false, source);
        }

        var matched = Reference().Matches(words);
        if (matched.Count > 1) return null;
        var reusesTargets = false;
        var sharesGroup = false;
        if (matched.Count == 1)
        {
            var reference = matched[0];
            var target = basis.Targets is [var sole] ? sole : null;
            var isGroup = reference.Value is "those creatures" or "they";
            string? expanded;
            if (isGroup)
            {
                var verb = TurnChangeVerb().Match(first);
                expanded = verb.Success && TurnChangeRows.Of(basis.Effect)?.Who is Affected.Each
                    ? first[..(verb.Index - 1)] : null;
            }
            else if (reference.Value == "each of those creatures")
                expanded = target is { Max: > 1 } && target.Description.EndsWith("target creatures", StringComparison.Ordinal)
                    ? "each of " + target.Description : null;
            else
                expanded = target is { Max: 1 } && RefersTo(reference.Value, target) ? target.Description : null;
            if (expanded is null) return null;
            var end = reference.Index + reference.Length;
            if (words.AsSpan(end).StartsWith(" also ", StringComparison.Ordinal)) end += " also".Length;
            words = words[..reference.Index] + expanded + words[end..];
            reusesTargets = !isGroup;
            sharesGroup = isGroup;
        }

        var another = words.IndexOf("another target ", StringComparison.Ordinal);
        if (another >= 0)
        {
            if (reusesTargets || sharesGroup || basis.Targets.Count != 1) return null;
            words = words.Remove(another, "another ".Length);
        }
        return (words, reusesTargets, sharesGroup, another >= 0, source);
    }

    // The damage target has its own request, while the amount reads the first instruction's target (CR 601.2c, 608.2b, 608.2h).
    internal static SpellDef? DamageFromFirstTarget(SpellDef basis, string words, CardEntity face)
    {
        const string prefix = "it deals damage equal to that permanent's mana value to ";
        if (!words.StartsWith(prefix, StringComparison.Ordinal)
            || basis.Targets is not [var prior] || !RefersTo("that permanent", prior)
            || basis.Effect is not EffectDef.Destroy { Who: Affected.Target { Slot: 0, Distributive: false } }
            || OneLineSpell.Read(face.Name + " deals 1 damage to " + words[prefix.Length..], face) is not
                { Spell: { Targets: [var recipient], Effect: EffectDef.DealDamage { Recipient: Affected.Target target } } })
            return null;

        var damage = new EffectDef.DealDamage(target with { Slot = 1 }, new QuantityDef.TargetPermanentManaValue(0));
        return new SpellDef(Seq.Of(prior, recipient), new EffectDef.Instructions(Seq.Of(basis.Effect, damage))
        {
            Joins = Seq.Of(EffectDef.StepJoin.Sentence),
        });
    }

    private static bool RefersTo(string reference, TargetSpec target) => reference switch
    {
        "that player" => target == TargetSpec.Player() || target == TargetSpec.Opponent(),
        "that creature" => target == TargetSpec.Creature() || NamesType(target, CardType.Creature),
        "that artifact" => NamesType(target, CardType.Artifact),
        "that permanent" => target.Filter is ZoneSelector { Zone: ZoneType.Battlefield },
        "that spell" => target.Filter is SpellSelector,
        "that card" => target.Filter is ZoneSelector { Zone: ZoneType.Graveyard } or GraveyardManaValueSelector,
        _ => false,
    };

    private static bool NamesType(TargetSpec target, CardType type) =>
        target.Filter is ZoneSelector { Zone: ZoneType.Battlefield } zone && Requires(zone.Filter, type);

    private static bool Requires(ObjectFilter filter, CardType type) => filter switch
    {
        ObjectFilter.HasCardType card => card.Type == type,
        ObjectFilter.And(var first, var second) => Requires(first, type) || Requires(second, type),
        ObjectFilter.Or(var first, var second) => Requires(first, type) && Requires(second, type),
        _ => false,
    };

    // The token creation instruction already read the objects, including the target of a copy. Only the count changes.
    internal static SpellDef? ThoseTokens(SpellDef basis, string words)
    {
        if (words.Split(' ') is not ["create", var amount, "of", "those", "tokens"]) return null;
        var count = Array.IndexOf(KeywordActionLineFamily.Words, amount);
        if (count < 2) return null;
        return basis.Effect.WithFixedTokenCount(new QuantityDef.Fixed(count), basis.Targets) is { } replacement
            ? new(basis.Targets, replacement) : null;
    }
}
