using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The named players choose cards from their own hands in turn order and discard them together
/// (CR 101.4, 608.2b, 609.3, 701.9b). A trigger may name a player or a defender from its event (CR 508.5).</summary>
internal sealed class PlayersDiscardRow : TriggerInstructionRow
{
    private static readonly NamedPlayerWords Players = new("discard", "discards", eachOther: true);
    private const string Random = " at random";
    private const string Domain = "domain — ";
    private const string Converge = "converge — ";
    private const string Power = "a number of cards equal to " + ObjectAmountWords.SacrificedCreaturePower;

    internal override string Id => "players-discard";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.PlayersDiscard),
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation,
        [.. Players.Prefixes, Domain + "target player discards ", Converge + "target player discards "]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.PlayersDiscard;
    internal override bool ReservesLegacyRecords => false;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.PlayersDiscard
        { UnlessKind: null, Who: Drawers.Target or Drawers.Each or Drawers.TriggeringPlayer or Drawers.DefendingPlayer or Drawers.EachOtherPlayer or Drawers.You } discard
        && (discard.Amount != DiscardAmount.Fixed || CardCount.Words(discard.Count, extended: true) is not null);

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is EffectDef.PlayersDiscard { Amount: DiscardAmount.Fixed or DiscardAmount.AnnouncedX or DiscardAmount.Hand or DiscardAmount.AllCardsInHand };

    internal override bool Joins(EffectDef effect) => Matches(effect);
    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.PlayersDiscard
        { Who: Drawers.Target or Drawers.TriggeringPlayer, Amount: DiscardAmount.Fixed };
    internal override string OptionalWords(string words) => Players.Optional(words);

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.PlayersDiscard { Who: Drawers.Target target } ? target.Slot : null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TargetSlot(effect) is not null ? targets is [var target] && LoseLifeEffectFamily.IsPlayer(target) : base.Takes(effect, targets);

    internal override TriggerOffer Needs(EffectDef effect) => effect.EventAmountNeeds;

    internal override InstructionHost JoinedHosts => InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = [.. Players.Prefixes, "discards "];

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        grammar is Grammar.Session session
            && (host == InstructionHost.Trigger || !NamesEventPlayer(phrase.Text))
            && !phrase.Text.EndsWith(Power, StringComparison.Ordinal)
            ? Read(phrase, session) : null;

    private static bool NamesEventPlayer(string text) => text.StartsWith("that ", StringComparison.Ordinal)
        || text.StartsWith("its ", StringComparison.Ordinal) || text.StartsWith("defending ", StringComparison.Ordinal);

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        Read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, session);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var label = phrase.Text.StartsWith(Domain, StringComparison.Ordinal) ? Domain
            : phrase.Text.StartsWith(Converge, StringComparison.Ordinal) ? Converge : null;
        if (label is not null) phrase = phrase with { Text = SliceInfo.Lower(phrase.Text[label.Length..]) };
        if (Players.Read(phrase.Text, session.Targets.Count) is not { } subject || subject.Who is Drawers.ObjectController)
            return null;
        var rest = phrase.Text.AsSpan(subject.Offset);
        var discard = label is null ? ReadCards(rest, subject.Who, fixedOwn: !phrase.AsStep) : null;
        if (discard is null && SaysCount(rest))
            discard = ReadCount(phrase with { Text = rest.ToString() }, session, subject.Who, label);
        if (discard is not null && subject.Target is { } target) session.DeclareTarget(target);
        return discard;
    }

    internal static bool ReadsCountedSpell(string text) =>
        (text.StartsWith("target ", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith(Domain, StringComparison.OrdinalIgnoreCase)
            || text.StartsWith(Converge, StringComparison.OrdinalIgnoreCase))
        && text.IndexOf(" discards ", StringComparison.Ordinal) is >= 0 and var at
        && SaysCount(text.AsSpan(at + " discards ".Length).TrimEnd('.'));

    private static bool SaysCount(ReadOnlySpan<char> words) => words.SequenceEqual(Power)
        || words.Contains(CountedSentence.ForEach, StringComparison.Ordinal)
        || words.StartsWith("X cards" + CountedSentence.WhereX, StringComparison.Ordinal);

    private static EffectDef.PlayersDiscard? ReadCount(Phrase words, IGrammar grammar, Drawers who, string? label)
    {
        if (words.Text == Power && label is null && who is Drawers.Target)
            return new(who, 1, Amount: DiscardAmount.PaidPower, Quantity: new QuantityDef.SacrificedPower());
        if (CountedSentence.CardsForEach(words, grammar) is QuantityDef.Scaled each
            && label == Label(each)) return new(who, 1, Amount: DiscardAmount.ForEach, Quantity: each);
        return CountedSentence.ReadWhereX(words, grammar) is { Head: "X cards", Amount: var x }
            && CountQuantityFamily.IsCounted(x) && label == Label(x)
            ? new(who, 1, Amount: DiscardAmount.DefinedX, Quantity: x) : null;
    }

    private static string? Label(QuantityDef amount)
    {
        if (amount.AsCounted is { Expression: Quantity.BasicLandTypesOf, Each: not null }) return Domain;
        return amount is QuantityDef.CastManaSpent.Colors ? Converge : null;
    }

    internal static EffectDef.PlayersDiscard? ReadCards(ReadOnlySpan<char> words, Drawers who, bool fixedOwn = false)
    {
        var random = words.EndsWith(Random, StringComparison.Ordinal);
        if (random) words = words[..^Random.Length];
        if (words is "X cards") return new(who, 1, Amount: DiscardAmount.AnnouncedX, AtRandom: random);
        if (!random && (who is Drawers.You ? words is "your hand" : words is "their hand"))
            return new(who, 1, Amount: DiscardAmount.Hand);
        if (!random && (who is Drawers.You ? words is "all the cards in your hand" : words is "all the cards in their hand"))
            return new(who, 1, Amount: DiscardAmount.AllCardsInHand);
        // Existing fixed self-discard steps keep the action/result record used by their readers (CR 603.12).
        return (who is not Drawers.You || random || fixedOwn) && CardCount.Read(words, extended: true) is { } count
            ? new(who, count, AtRandom: random) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (!Matches(effect) || effect is not EffectDef.PlayersDiscard discard) return null;
        var head = Players.Render(discard.Who, renderer);
        var amount = discard.Amount switch
        {
            DiscardAmount.AnnouncedX => "X cards",
            DiscardAmount.Hand => discard.Who is Drawers.You ? "your hand" : "their hand",
            DiscardAmount.AllCardsInHand => discard.Who is Drawers.You ? "all the cards in your hand" : "all the cards in their hand",
            DiscardAmount.ForEach when discard.Quantity is QuantityDef.Scaled each =>
                CountedSentence.PrintCardsForEach(each, renderer.Render(NodeKind.Quantity, each)),
            DiscardAmount.DefinedX => CountedSentence.Insert("X cards", discard.Quantity!, CountedSentence.Placement.DefinedX, renderer),
            DiscardAmount.PaidPower => Power,
            _ => CardCount.Words(discard.Count, extended: true),
        };
        if (head is null) return null;
        var words = head + amount + (discard.AtRandom ? Random : "");
        return discard.Quantity is { } quantity && Label(quantity) is { } label
            ? label + char.ToUpperInvariant(words[0]) + words[1..] : words;
    }
}
