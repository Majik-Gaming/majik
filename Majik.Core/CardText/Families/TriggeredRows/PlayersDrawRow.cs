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
    private const string ChosenPlayer = "target player draws ";
    private const string Both = "you and that player each draw that many cards";
    private const string ItsController = "its controller ";
    private const string CreatureController = "that creature's controller ";
    private const string ControllerMayDraw = "its controller may draw ";

    internal override string Id => "players-draw";
    private static readonly OpponentDrawsSpellRow OpponentDraw = new();
    // An activation says "Each player draws ..." too.
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.PlayersDraw), InstructionHost.Activation,
        ["each player draws "]);
    internal override bool MatchesExposed(EffectDef effect) => Matches(effect)
        && effect is EffectDef.PlayersDraw { Who: Drawers.Each { Group: DamagedPlayers.Each } };
    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        ReadEach(SliceInfo.Lower(phrase.Text));
    internal override InstructionHost JoinedHosts => InstructionHost.Trigger | InstructionHost.Activation | InstructionHost.Spell;
    internal override IReadOnlyList<string> JoinedWords { get; } = [EachPlayer, ChosenPlayer, "target opponent draws ", "draws "];

    internal override bool MatchesJoined(EffectDef effect, InstructionHost host) => IsJoinedDraw(effect);
    private static bool IsJoinedDraw(EffectDef effect) => effect is EffectDef.PlayersDraw
        { Who: Drawers.Each { Group: DamagedPlayers.Each } or Drawers.Target { Slot: 0 },
            Count: QuantityDef.Fixed, CountedByDrawer: false, Additional: false, MayDraw: false };
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.PlayersDraw
        { Who: Drawers.Target { Slot: 0 }, Count: QuantityDef.Fixed, CountedByDrawer: false, Additional: false };
    internal override bool TakesJoined(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.PlayersDraw { Who: Drawers.Target } && IsJoinedDraw(effect)
            ? targets is [var target] && LoseLifeEffectFamily.IsPlayer(target) : Takes(effect, targets);
    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        ReadEach(phrase.Text)
        ?? (grammar is Grammar.Session session && phrase.Text.StartsWith(ChosenPlayer, StringComparison.Ordinal)
            ? Read(phrase, session) : OpponentDraw.Read(phrase, grammar));

    internal override bool Records(EffectDef effect) => effect is EffectDef.PlayersDraw { Who: not Drawers.TriggeringPlayer };

    internal override bool Matches(EffectDef effect) => IsOptionalControllerDraw(effect) || MatchesJoined(effect) || IsPaired(effect) || IsEventDraw(effect) || effect is EffectDef.PlayersDraw
    {
        Who: Drawers.Each each, Count: QuantityDef.Fixed { Value: var cards }, CountedByDrawer: false, Additional: false,
    } && (each.Group == DamagedPlayers.Each ? cards is 1 or 2 : cards == 1)
        || effect is EffectDef.PlayersDraw { Who: Drawers.ObjectController, Count: QuantityDef.Fixed, CountedByDrawer: false, Additional: false };

    private static bool IsEventDraw(EffectDef effect) => effect is EffectDef.PlayersDraw
    {
        Who: Drawers.YouAnd { Others: Drawers.TriggeringPlayer }, Count: var count,
        CountedByDrawer: false, Additional: false,
    } && QuantityDef.TriggeringEventAmount.IsCombatDamage(count);

    private static bool IsOptionalControllerDraw(EffectDef effect) => effect is EffectDef.PlayersDraw
    {
        Who: Drawers.ObjectController { SaysThatCreature: false }, Count: QuantityDef.Fixed { Value: > 0 },
        CountedByDrawer: false, Additional: false, MayDraw: true,
    };

    internal override TriggerOffer Needs(EffectDef effect) => IsOptionalControllerDraw(effect) ? TriggerOffer.BattlefieldCreature
        : effect is EffectDef.PlayersDraw { Who: Drawers.ObjectController } ? TriggerOffer.ObjectController
            : IsEventDraw(effect) ? TriggerOffer.Player | effect.EventAmountNeeds : TriggerOffer.None;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        IsOptionalControllerDraw(effect) && trigger is TriggerDef.ObjectHitsAPlayer
        || effect is not EffectDef.PlayersDraw { Who: Drawers.ObjectController }
        || trigger is TriggerDef.ObjectLeaves { OneOrMore: false, OrSelf: false } leaves
            && TriggerDef.ObjectLeaves.OnlyType(leaves.What, Cards.Types.CardType.Creature);

    private static bool IsPaired(EffectDef effect) => effect is EffectDef.PlayersDraw { Additional: false }
        && PairedDrawPhrase.Render(effect, slot: 0) is not null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        MatchesJoined(effect) || IsPaired(effect)
            ? targets is [var target] && (target == TargetSpec.Opponent()
                || MatchesJoined(effect) && target == TargetSpec.Player()) : base.Takes(effect, targets);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (text.StartsWith(ChosenPlayer, StringComparison.Ordinal)
            && DrawnCards.Read(text.AsSpan(ChosenPlayer.Length)) is QuantityDef.Fixed chosenCount)
            return new EffectDef.PlayersDraw(new Drawers.Target(session.DeclareTarget(TargetSpec.Player())), chosenCount);
        if (text.StartsWith(ControllerMayDraw, StringComparison.Ordinal) && phrase.Referent == Referent.TriggeringPermanent
            && DrawnCards.Read(text.AsSpan(ControllerMayDraw.Length)) is QuantityDef.Fixed { Value: > 0 } optionalCount)
            return new EffectDef.PlayersDraw(new Drawers.ObjectController(), optionalCount, MayDraw: true);
        if (text == Both && QuantityDef.TriggeringEventAmount.DamageOf(phrase.EventAmount) is { } damageCount
            && QuantityDef.TriggeringEventAmount.IsCombatDamage(damageCount))
            return new EffectDef.PlayersDraw(new Drawers.YouAnd(new Drawers.TriggeringPlayer()), damageCount);
        if (text == EachOpponent)
            return new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Opponents), QuantityDef.Of(1));
        var controller = text.StartsWith(CreatureController, StringComparison.Ordinal) ? CreatureController
            : text.StartsWith(ItsController, StringComparison.Ordinal) ? ItsController : null;
        if (controller is not null)
        {
            var rest = text[controller.Length..];
            const string draws = "draws ";
            const string mayDraw = "may draw ";
            var optional = rest.StartsWith(mayDraw, StringComparison.Ordinal);
            var verb = optional ? mayDraw : draws;
            return rest.StartsWith(verb, StringComparison.Ordinal) && DrawnCards.Read(rest.AsSpan(verb.Length)) is QuantityDef.Fixed count
                ? new EffectDef.PlayersDraw(new Drawers.ObjectController(controller == CreatureController), count) { MayDraw = optional }
                : null;
        }
        return ReadEach(text) ?? OpponentDraw.Read(phrase, session) ?? PairedDrawPhrase.Read(phrase, session);
    }

    private static EffectDef? ReadEach(string text) =>
        text.StartsWith(EachPlayer, StringComparison.Ordinal)
            && DrawnCards.Read(text.AsSpan(EachPlayer.Length)) is QuantityDef.Fixed count
            ? new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), count) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var draw = (EffectDef.PlayersDraw)effect;
        if (IsOptionalControllerDraw(draw)) return ControllerMayDraw + DrawnCards.Words(draw.Count);
        if (IsEventDraw(draw)) return Both;
        if (draw.Who is Drawers.Target target)
            return renderer.Target(target.Slot) == TargetSpec.Player() ? ChosenPlayer + DrawnCards.Words(draw.Count)
                : OpponentDrawsSpellRow.Print(draw.Count);
        if (draw.Who is Drawers.YouAnd) return PairedDrawPhrase.Render(draw, slot: 0);
        if (draw.Who is Drawers.ObjectController controller)
            return (controller.SaysThatCreature ? CreatureController : ItsController)
                + (draw.MayDraw ? "may draw " : "draws ") + DrawnCards.Words(draw.Count);
        return draw.Who is Drawers.Each { Group: DamagedPlayers.Opponents }
            ? EachOpponent : EachPlayer + DrawnCards.Words(draw.Count);
    }
}
