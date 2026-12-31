using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    internal virtual bool CanRepeatForAttackers => false;

    internal virtual ValueTask CreateForAttackers(ResolutionContext resolution, IEnumerable<Player> creators) =>
        ValueTask.CompletedTask;

    /// <summary>Creates the controller's batch first, then repeats it for each opponent still attacking the
    /// recorded defender (CR 508.6, 608.2c/e). Each player applies their own replacements (CR 111.2, 614.16).</summary>
    public sealed record AttackedPlayerRewards(EffectDef Creation) : EffectDef
    {
        private static readonly Affected.OpponentsAttackingThatPlayer Attackers = new();

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Creation.CausesWatchedAction(trigger);

        internal override BotIntent Intent => BotIntent.Token;
        internal override TriggerOffer EventAmountNeeds => Creation.EventAmountNeeds;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Players.Player player) => 0;
        public override bool TakesLife() => false;
        public override int LifeChange(LibraryTakeProbe probe, Players.Player player) => 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Creation.CanRepeatForAttackers && Creation.SourceIn(writer) is { } creation
                ? $"new EffectDef.AttackedPlayerRewards({creation})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (!Creation.CanRepeatForAttackers) return;
            await Creation.Resolve(context).ConfigureAwait(false);
            var recipients = Attackers.Resolve(context);
            if (recipients.Count == 0 || !context.Controller.IsInGame) return;

            var resolution = context.Resolution;
            var creators = EachPlayer.Of(resolution).Where(recipients.Contains);
            await Creation.CreateForAttackers(resolution, creators).ConfigureAwait(false);
        }
    }
}
