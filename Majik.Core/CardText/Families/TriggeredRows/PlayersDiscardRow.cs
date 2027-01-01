using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The named players choose cards from their own hands in turn order and discard them together
/// (CR 101.4, 608.2b, 609.3, 701.9b). A trigger may name a player or a defender from its event (CR 508.5).</summary>
internal sealed class PlayersDiscardRow : TriggerInstructionRow
{
    private static readonly NamedPlayerWords Players = new("discard", "discards");
    private const string Random = " at random";

    internal override string Id => "players-discard";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.PlayersDiscard),
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation,
        Players.Prefixes);

    internal override bool Records(EffectDef effect) => effect is EffectDef.PlayersDiscard;
    internal override bool ReservesLegacyRecords => false;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.PlayersDiscard
        { UnlessKind: null, Who: Drawers.Target or Drawers.Each or Drawers.TriggeringPlayer or Drawers.DefendingPlayer or Drawers.You } discard
        && (discard.Amount != DiscardAmount.Fixed || CardCount.Words(discard.Count, extended: true) is not null);

    internal override bool Joins(EffectDef effect) => effect is EffectDef.PlayersDiscard
        { Who: Drawers.TriggeringPlayer { Wording: EventPlayerWording.ThatOpponent }, Amount: DiscardAmount.Fixed };
    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.PlayersDiscard
        { Who: Drawers.Target or Drawers.TriggeringPlayer, Amount: DiscardAmount.Fixed };
    internal override string OptionalWords(string words) => Players.Optional(words);

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.PlayersDiscard { Who: Drawers.Target target } ? target.Slot : null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TargetSlot(effect) is not null ? targets is [var target] && LoseLifeEffectFamily.IsPlayer(target) : base.Takes(effect, targets);

    internal override TriggerOffer Needs(EffectDef effect) => NamedPlayerWords.Needs((effect as EffectDef.PlayersDiscard)?.Who);

    internal override InstructionHost JoinedHosts => InstructionHost.Trigger;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["that opponent discards "];

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        grammar is Grammar.Session session && phrase.Text.StartsWith(JoinedWords[0], StringComparison.Ordinal)
            ? Read(phrase, session) : null;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        Read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, session);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (Players.Read(phrase.Text, session.Targets.Count) is not { } subject) return null;
        var discard = ReadCards(phrase.Text.AsSpan(subject.Offset), subject.Who, fixedOwn: !phrase.AsStep);
        if (discard is not null && subject.Target is { } target) session.DeclareTarget(target);
        return discard;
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
            _ => CardCount.Words(discard.Count, extended: true),
        };
        return head is null ? null : head + amount + (discard.AtRandom ? Random : "");
    }
}
