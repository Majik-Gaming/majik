using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"X. If [condition], Y instead." in a spell or ability that is resolving: one of the two instructions is
    /// followed. The condition is asked once, as the instruction is reached (CR 608.2c, 608.2h); it is no intervening "if"
    /// (CR 603.4), no replacement effect (CR 614) and no choice made as the ability is announced.</summary>
    internal sealed record InsteadIf(ConditionDef If, EffectDef Usually, EffectDef Instead) : EffectDef
    {
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Usually.CausesWatchedAction(trigger) || Instead.CausesWatchedAction(trigger);

        internal override BotIntent Intent => Usually.Intent | Instead.Intent;
        internal override bool ExilesGraveyardTarget(int slot) =>
            Usually.ExilesGraveyardTarget(slot) || Instead.ExilesGraveyardTarget(slot);

        // Read as the condition stands, with the spell not yet in the graveyard (CR 608.2n).
        internal override IReadOnlyList<ValueObjects.ManaCost>? ManaForThisStep(Player caster, ICard spell,
            IReadOnlyList<Player> players) => If.AsksOnlyPlayers && spell is Card card
                ? (If.HoldsFor(caster, card, players) ? Instead : Usually).ManaForThisStep(caster, spell, players)
                : null;

        internal override string? SelfWords => Usually.SelfWords ?? Instead.SelfWords;

        internal override bool ReadsAnnouncedX => Usually.ReadsAnnouncedX || Instead.ReadsAnnouncedX;

        public override bool DrawsAnnouncedX() => Usually.DrawsAnnouncedX() || Instead.DrawsAnnouncedX();

        internal override bool ReadsCastSpellPower => Usually.ReadsCastSpellPower || Instead.ReadsCastSpellPower;

        internal override bool NamesTriggeringCast => Usually.NamesTriggeringCast || Instead.NamesTriggeringCast;

        internal override TriggerOffer EventAmountNeeds => Usually.EventAmountNeeds | Instead.EventAmountNeeds;

        internal override bool ContainsModalChoice => Usually.ContainsModalChoice || Instead.ContainsModalChoice;

        internal override IEnumerable<LinkDef> Links => Usually.Links.Concat(Instead.Links);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Condition(If) is { } condition && Usually.SourceIn(writer) is { } usually
                && Instead.SourceIn(writer) is { } instead
                ? $"new EffectDef.InsteadIf({condition},\n                {usually},\n                {instead})"
                : null;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Math.Max(Usually.CardsTakenFromLibrary(probe, player), Instead.CardsTakenFromLibrary(probe, player));

        public override bool TakesLife() => Usually.TakesLife() || Instead.TakesLife();

        // The worse of the two: which is followed is known only as it resolves.
        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(Usually.LifeChange(probe, player), Instead.LifeChange(probe, player));

        internal override ValueTask Resolve(EffectContext context) =>
            (If.Holds(context) ? Instead : Usually).Resolve(context);
    }
}
