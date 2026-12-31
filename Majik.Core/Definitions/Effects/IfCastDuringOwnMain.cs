using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 109.5, 505.1, 601.2i, 608.2c, 707.10. An instruction guarded by the spell's cast history.
    /// The other branch is optional. Any targets of either branch are announced by the spell.</summary>
    public sealed record IfCastDuringOwnMain(EffectDef DuringMain, EffectDef? Otherwise = null) : EffectDef
    {
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            DuringMain.CausesWatchedAction(trigger) || Otherwise?.CausesWatchedAction(trigger) == true;

        internal override BotIntent Intent => DuringMain.Intent | (Otherwise?.Intent ?? BotIntent.None);

        internal override string? SelfWords => DuringMain.SelfWords ?? Otherwise?.SelfWords;

        internal override bool ReadsAnnouncedX => DuringMain.ReadsAnnouncedX || Otherwise?.ReadsAnnouncedX == true;

        internal override TriggerOffer EventAmountNeeds =>
            DuringMain.EventAmountNeeds | (Otherwise?.EventAmountNeeds ?? TriggerOffer.None);

        internal override IEnumerable<LinkDef> Links => DuringMain.Links.Concat(Otherwise?.Links ?? []);

        internal override StackTargetOperations StackOperationsAt(int slot) =>
            DuringMain.StackOperationsAt(slot) | (Otherwise?.StackOperationsAt(slot) ?? StackTargetOperations.None);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (DuringMain.SourceIn(writer) is not { } main) return null;
            if (Otherwise is null) return $"new EffectDef.IfCastDuringOwnMain({main})";
            return Otherwise.SourceIn(writer) is { } other ? $"new EffectDef.IfCastDuringOwnMain({main}, {other})" : null;
        }

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Math.Max(DuringMain.CardsTakenFromLibrary(probe, player),
                Otherwise?.CardsTakenFromLibrary(probe, player) ?? 0);

        public override bool DrawsAnnouncedX() => DuringMain.DrawsAnnouncedX() || Otherwise?.DrawsAnnouncedX() == true;

        public override bool TakesLife() => DuringMain.TakesLife() || Otherwise?.TakesLife() == true;

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(DuringMain.LifeChange(probe, player), Otherwise?.LifeChange(probe, player) ?? 0);

        internal override ValueTask Resolve(EffectContext context) =>
            (context.Resolution.CastDuringControllersMainPhase ? DuringMain : Otherwise)?.Resolve(context)
                ?? ValueTask.CompletedTask;
    }
}
