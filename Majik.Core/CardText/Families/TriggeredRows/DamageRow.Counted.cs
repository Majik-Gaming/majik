using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed partial class DamageRow
{
    private const string Domain = "domain — ";
    private const string Converge = "converge — ";
    private const string Damage = "damage";
    internal const string ExiledPower = " equal to the exiled card's power";
    private const string Gain = " and you gain X life";

    private static bool IsCountedDamageText(ReadOnlySpan<char> text) =>
        text.Contains(" damage", StringComparison.Ordinal)
        && (text.Contains(CountedSentence.WhereX, StringComparison.Ordinal)
            || text.Contains(CountedSentence.EqualTo, StringComparison.Ordinal)
            || text.Contains(CountedSentence.ForEach, StringComparison.Ordinal));

    private static EffectDef? ReadCounted(Phrase phrase, Grammar.Session session, bool readsObjectAmount = false)
    {
        var domain = phrase.Text.StartsWith(Domain, StringComparison.OrdinalIgnoreCase);
        var converge = !domain && phrase.Text.StartsWith(Converge, StringComparison.OrdinalIgnoreCase);
        var label = domain ? Domain.Length : converge ? Converge.Length : 0;
        if (label > 0) phrase = phrase with { Text = phrase.Text[label..] };
        var defined = CountedSentence.ReadWhereX(phrase, session);
        var slot = defined is { } x ? (x.Head, x.Amount, CountedSentence.Placement.DefinedX)
            : (readsObjectAmount ? ReadExiledPower(phrase) : null) ?? ReadAttackerCount(phrase) ?? CountedSentence.ReadEqualTo(phrase, session, " " + Damage, readsObjectAmount)
                ?? ReadDamageForEach(phrase, session);
        if (slot is not { } filled || (!CountQuantityFamily.IsCounted(filled.Amount)
                && !(readsObjectAmount && filled.Amount is QuantityDef.SacrificedPower or QuantityDef.ExiledCardPower))
            || domain && filled.Amount.AsCounted?.Expression is not Quantity.BasicLandTypesOf
            || converge && filled.Amount is not QuantityDef.CastManaSpent.Colors) return null;

        var (body, amount, place) = filled;
        var drain = place == CountedSentence.Placement.DefinedX && body.EndsWith(Gain, StringComparison.Ordinal);
        if (drain) body = body[..^Gain.Length];
        var originalVerb = body.StartsWith(Have, StringComparison.Ordinal) ? Deal : Deals;
        var numericBody = place switch
        {
            CountedSentence.Placement.DefinedX when amount is not QuantityDef.Scaled => body,
            CountedSentence.Placement.EqualToAfterInstruction or CountedSentence.Placement.EqualToBeforeRecipient
                when amount is not QuantityDef.Scaled => ReplaceAmount(body, originalVerb, Damage),
            CountedSentence.Placement.AfterInstruction when amount is QuantityDef.Scaled scaled =>
                ReplaceAmount(body, originalVerb, DefinitionLiterals.Number(scaled.Multiplier) + " " + Damage),
            _ => null,
        };
        if (numericBody is null) return null;

        var trial = Grammar.Engine.Start(phrase.Card);
        trial.UseTargets(session.Targets);
        if (ReadDamage(phrase with { Text = numericBody }, trial, counted: true) is not { Amount: QuantityDef.X } hit
            || drain && hit.Recipient is not Affected.Target) return null;
        var result = new EffectDef.WhereX(amount, drain
            ? new EffectDef.Instructions(Seq.Of<EffectDef>(hit, new EffectDef.GainLife(QuantityDef.AnnouncedX)))
                { Joins = Seq.Of(EffectDef.StepJoin.And) }
            : hit) { AmountPlacement = place, Domain = domain, Converge = converge };

        var printed = RenderCounted(result, hit, trial);
        if (printed is null) return null;
        if (label > 0) printed = printed[label..];
        if (phrase.Text.StartsWith(Have, StringComparison.Ordinal)) printed = OptionalDamageWords(printed);
        if (phrase.Text != printed) return null;
        for (var i = session.Targets.Count; i < trial.Targets.Count; i++) session.DeclareTarget(trial.Targets[i]);
        return result;
    }

    // "The exiled card" is the one a spell's own cost exiles; the spell family holds the words to that cost.
    private static (string Body, QuantityDef Amount, CountedSentence.Placement Position)? ReadExiledPower(Phrase phrase)
    {
        var at = phrase.Text.IndexOf(ExiledPower + " to ", StringComparison.Ordinal);
        if (at < 0) return null;
        return (phrase.Text.Remove(at, ExiledPower.Length), new QuantityDef.ExiledCardPower(),
            CountedSentence.Placement.EqualToBeforeRecipient);
    }

    // The count of attackers, read for the sentence that hits them: no other count of attackers has a game yet.
    private static (string Body, QuantityDef Amount, CountedSentence.Placement Position)? ReadAttackerCount(Phrase phrase)
    {
        const string counted = " equal to the number of attacking creatures";
        return phrase.Text.EndsWith(" to " + ThoseAttackers + counted, StringComparison.Ordinal)
            ? (phrase.Text[..^counted.Length], new QuantityDef.InView(CountNoun.CurrentAttackers),
                CountedSentence.Placement.EqualToAfterInstruction)
            : null;
    }

    private static (string Body, QuantityDef Amount, CountedSentence.Placement Position)? ReadDamageForEach(
        Phrase phrase, Grammar.Session session)
    {
        var words = phrase.Text;
        var separator = words.IndexOf(CountedSentence.ForEach, StringComparison.Ordinal);
        if (separator < 0) return null;
        var have = words.StartsWith(Have, StringComparison.Ordinal);
        return SourceDamagePhrase.Read(words[(have ? Have.Length : 0)..separator], have ? Deal : Deals)
            is { Amount: QuantityDef.Fixed printed }
            ? CountedSentence.ReadForEach(phrase, session, multiplier: printed.Value) : null;
    }

    private static string? ReplaceAmount(string body, string verb, string printed)
    {
        var before = body.IndexOf(verb + printed + " to ", StringComparison.Ordinal);
        return before <= 0 ? null : body.Remove(before + verb.Length, printed.Length).Insert(before + verb.Length, "X " + Damage);
    }

    internal static string? CountedTargetWords(EffectDef effect, TargetSpec target)
    {
        if (effect is not EffectDef.WhereX bound
            || bound.CountedDamage() is not { Recipient: Affected.Target { Slot: 0 } } hit) return null;
        var renderer = Grammar.Engine.Start();
        renderer.UseTargets([target]);
        return RenderCounted(bound, hit, renderer) is { } printed ? SliceInfo.Sentence(printed) : null;
    }

    internal static string? CountedQuestion(EffectDef.WhereX bound, IReadOnlyList<TargetSpec> targets)
    {
        if (targets is not [var target] || CountedTargetWords(bound, target) is not { } printed) return null;
        var verb = printed.IndexOf(Deals, StringComparison.Ordinal);
        return verb < 0 ? null : "deal " + printed[(verb + Deals.Length)..];
    }

    internal static string? RenderCounted(EffectDef.WhereX bound, EffectDef.DealDamage hit, IRenderer renderer)
    {
        var recipient = RecipientWords(hit, renderer, counted: true);
        if (recipient is null || hit.PrintedSource is null || bound.AmountPlacement is not { } place) return null;
        var to = " to " + recipient;
        var number = place switch
        {
            CountedSentence.Placement.DefinedX => "X ",
            CountedSentence.Placement.AfterInstruction when bound.Amount is QuantityDef.Scaled scaled =>
                DefinitionLiterals.Number(scaled.Multiplier) + " ",
            _ => "",
        };
        var body = hit.PrintedSource + Deals + number + Damage + to + (bound.Then is EffectDef.Instructions ? Gain : "");
        if (bound.Amount is QuantityDef.ExiledCardPower)
            return place == CountedSentence.Placement.EqualToBeforeRecipient
                ? hit.PrintedSource + Deals + Damage + ExiledPower + to : null;
        return (bound.Domain ? Domain : bound.Converge ? Converge : "") + CountedSentence.Insert(body, bound.Amount, place, renderer, followingVerb: to);
    }
}
