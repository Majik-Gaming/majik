using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Each player draws a card", "each player draws two cards", "each opponent draws a card": everybody named draws
/// in turn order. A paired draw for you and a target opponent uses one target (CR 115.1, 121.2c, 608.2b).</summary>
internal sealed class PlayersDrawRow : TriggerInstructionRow
{
    private const string EachPlayer = "each player draws ";
    private const string EachOpponent = "each opponent draws a card";
    private const string Both = "you and that player each draw that many cards";

    internal override string Id => "players-draw";
    private static readonly OpponentDrawsSpellRow OpponentDraw = new();
    // An activation says "Each player draws ..." too.
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.PlayersDraw), InstructionHost.Activation,
        ["each player draws "]);
    internal override bool MatchesExposed(EffectDef effect) => Matches(effect)
        && effect is EffectDef.PlayersDraw { Who: Drawers.Each { Group: DamagedPlayers.Each } };
    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        ReadEach(SliceInfo.Lower(phrase.Text));
    internal override InstructionHost JoinedHosts => InstructionHost.Trigger;
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.PlayersDraw
        { Who: Drawers.Target { Slot: 0 }, Count: QuantityDef.Fixed, CountedByDrawer: false, Additional: false };
    internal override bool TakesJoined(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        MatchesJoined(effect) ? targets is [var target] && target == TargetSpec.Opponent() : Takes(effect, targets);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) => OpponentDraw.Read(phrase, grammar);

    internal override bool Records(EffectDef effect) => effect is EffectDef.PlayersDraw { Who: not Drawers.TriggeringPlayer };

    internal override bool Matches(EffectDef effect) => MatchesJoined(effect) || IsPaired(effect) || IsEventDraw(effect) || effect is EffectDef.PlayersDraw
    {
        Who: Drawers.Each each, Count: QuantityDef.Fixed { Value: var cards }, CountedByDrawer: false, Additional: false,
    } && (each.Group == DamagedPlayers.Each ? cards is 1 or 2 : cards == 1);

    private static bool IsEventDraw(EffectDef effect) => effect is EffectDef.PlayersDraw
    {
        Who: Drawers.YouAnd { Others: Drawers.TriggeringPlayer }, Count: var count,
        CountedByDrawer: false, Additional: false,
    } && QuantityDef.TriggeringEventAmount.IsCombatDamage(count);

    internal override TriggerOffer Needs(EffectDef effect) =>
        IsEventDraw(effect) ? TriggerOffer.Player | effect.EventAmountNeeds : TriggerOffer.None;

    private static bool IsPaired(EffectDef effect) => effect is EffectDef.PlayersDraw { Additional: false }
        && PairedDrawPhrase.Render(effect, slot: 0) is not null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        MatchesJoined(effect) || IsPaired(effect)
            ? targets is [var target] && target == TargetSpec.Opponent() : base.Takes(effect, targets);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (text == Both && QuantityDef.TriggeringEventAmount.DamageOf(phrase.EventAmount) is { } count
            && QuantityDef.TriggeringEventAmount.IsCombatDamage(count))
            return new EffectDef.PlayersDraw(new Drawers.YouAnd(new Drawers.TriggeringPlayer()), count);
        if (text == EachOpponent)
            return new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Opponents), QuantityDef.Of(1));
        return ReadEach(text) ?? OpponentDraw.Read(phrase, session) ?? PairedDrawPhrase.Read(phrase, session);
    }

    private static EffectDef? ReadEach(string text) =>
        text.StartsWith(EachPlayer, StringComparison.Ordinal)
            && DrawnCards.Read(text.AsSpan(EachPlayer.Length)) is QuantityDef.Fixed count
            ? new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), count) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var draw = (EffectDef.PlayersDraw)effect;
        if (IsEventDraw(draw)) return Both;
        if (draw.Who is Drawers.Target) return OpponentDrawsSpellRow.Print(draw.Count);
        if (draw.Who is Drawers.YouAnd) return PairedDrawPhrase.Render(draw, slot: 0);
        return draw.Who is Drawers.Each { Group: DamagedPlayers.Opponents }
            ? EachOpponent : EachPlayer + DrawnCards.Words(draw.Count);
    }
}
