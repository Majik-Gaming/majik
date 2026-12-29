using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The named players choose cards from their own hands in turn order and discard them together
/// (CR 101.4, 608.2b, 609.3, 701.9b). A trigger may name a player or a defender from its event (CR 508.5).</summary>
internal sealed class PlayersDiscardRow : TriggerInstructionRow
{
    private const string Player = "target player discards ";
    private const string Opponent = "target opponent discards ";
    private const string EachPlayer = "each player discards ";
    private const string EachOpponent = "each opponent discards ";
    private const string EventPlayer = "that player discards ";
    private const string Defender = "defending player discards ";
    private const string OptionalPlayer = "have target player discard ";
    private const string OptionalOpponent = "have target opponent discard ";
    private const string OptionalEventPlayer = "have that player discard ";
    private const string Own = "discard ";
    private const string Random = " at random";

    internal override string Id => "players-discard";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.PlayersDiscard),
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation,
        [Player, Opponent, EachPlayer, EachOpponent, EventPlayer, Defender, Own]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.PlayersDiscard;
    internal override bool ReservesLegacyRecords => false;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.PlayersDiscard
        { UnlessKind: null, Who: Drawers.Target or Drawers.Each or Drawers.TriggeringPlayer or Drawers.DefendingPlayer or Drawers.You } discard
        && (discard.Amount != DiscardAmount.Fixed || CardCount.Words(discard.Count, extended: true) is not null);

    internal override bool Joins(EffectDef effect) => false;
    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.PlayersDiscard
        { Who: Drawers.Target or Drawers.TriggeringPlayer, Amount: DiscardAmount.Fixed };
    internal override string OptionalWords(string words) => "have " + words.Replace(" discards ", " discard ", StringComparison.Ordinal);

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.PlayersDiscard { Who: Drawers.Target target } ? target.Slot : null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TargetSlot(effect) is not null ? targets is [var target] && LoseLifeEffectFamily.IsPlayer(target) : base.Takes(effect, targets);

    internal override TriggerOffer Needs(EffectDef effect) => (effect as EffectDef.PlayersDiscard)?.Who switch
    {
        Drawers.TriggeringPlayer => TriggerOffer.Player,
        Drawers.DefendingPlayer => TriggerOffer.DefendingPlayer,
        _ => TriggerOffer.None,
    };

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        Read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, session);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text.AsSpan();
        if (text.StartsWith(Player, StringComparison.Ordinal)) return ReadTarget(text[Player.Length..], TargetSpec.Player(), session);
        if (text.StartsWith(Opponent, StringComparison.Ordinal)) return ReadTarget(text[Opponent.Length..], TargetSpec.Opponent(), session);
        if (text.StartsWith(OptionalPlayer, StringComparison.Ordinal))
            return ReadTarget(text[OptionalPlayer.Length..], TargetSpec.Player(), session);
        if (text.StartsWith(OptionalOpponent, StringComparison.Ordinal))
            return ReadTarget(text[OptionalOpponent.Length..], TargetSpec.Opponent(), session);
        if (text.StartsWith(OptionalEventPlayer, StringComparison.Ordinal) && session.Targets.Count == 0)
            return ReadCards(text[OptionalEventPlayer.Length..], new Drawers.TriggeringPlayer());
        if (text.StartsWith(EachPlayer, StringComparison.Ordinal))
            return ReadCards(text[EachPlayer.Length..], new Drawers.Each(DamagedPlayers.Each));
        if (text.StartsWith(EachOpponent, StringComparison.Ordinal))
            return ReadCards(text[EachOpponent.Length..], new Drawers.Each(DamagedPlayers.Opponents));
        if (text.StartsWith(EventPlayer, StringComparison.Ordinal) && session.Targets.Count == 0)
            return ReadCards(text[EventPlayer.Length..], new Drawers.TriggeringPlayer());
        if (text.StartsWith(Defender, StringComparison.Ordinal))
            return ReadCards(text[Defender.Length..], new Drawers.DefendingPlayer());
        if (text.StartsWith(Own, StringComparison.Ordinal))
            return ReadCards(text[Own.Length..], new Drawers.You(), fixedOwn: !phrase.AsStep);
        return null;
    }

    private static EffectDef? ReadTarget(ReadOnlySpan<char> words, TargetSpec target, Grammar.Session session)
    {
        var discard = ReadCards(words, new Drawers.Target(session.Targets.Count));
        if (discard is not null) session.DeclareTarget(target);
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
        var head = discard.Who switch
        {
            Drawers.Target target when renderer.Target(target.Slot) == TargetSpec.Player() => Player,
            Drawers.Target target when renderer.Target(target.Slot) == TargetSpec.Opponent() => Opponent,
            Drawers.Each { Group: DamagedPlayers.Each } => EachPlayer,
            Drawers.Each => EachOpponent,
            Drawers.TriggeringPlayer => EventPlayer,
            Drawers.DefendingPlayer => Defender,
            Drawers.You => Own,
            _ => null,
        };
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
