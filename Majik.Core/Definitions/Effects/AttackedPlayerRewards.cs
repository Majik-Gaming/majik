using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Primitives;
using Majik.Core.Tokens;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Creates the controller's batch first, then repeats it for each opponent still attacking the
    /// recorded defender (CR 508.6, 608.2c/e). Each player applies their own replacements (CR 111.2, 614.16).</summary>
    public sealed record AttackedPlayerRewards(EffectDef Creation) : EffectDef
    {
        private static readonly Affected.OpponentsAttackingThatPlayer Attackers = new();

        internal override BotIntent Intent => BotIntent.Token;
        internal override TriggerOffer EventAmountNeeds => Creation.EventAmountNeeds;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Players.Player player) => 0;
        public override bool TakesLife() => false;
        public override int LifeChange(LibraryTakeProbe probe, Players.Player player) => 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            AttackedPlayerRewardsRow.Supports(Creation) && Creation.SourceIn(writer) is { } creation
                ? $"new EffectDef.AttackedPlayerRewards({creation})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (!AttackedPlayerRewardsRow.Supports(Creation)) return;
            await Creation.Resolve(context).ConfigureAwait(false);
            var recipients = Attackers.Resolve(context);
            if (recipients.Count == 0 || !context.Controller.IsInGame) return;

            var resolution = context.Resolution;
            var creators = EachPlayer.Of(resolution).Where(recipients.Contains);
            switch (Creation)
            {
                case CreatePredefinedTokens predefined:
                    await CreatePredefinedTokenEffect.CreateBatchAsync(predefined.Token, 1, predefined.Tapped,
                        resolution, creators).ConfigureAwait(false);
                    break;
                case CreateCreatureTokens creature:
                    await TokenFactory.CreateForPlayersAsync(creature.TokenSpec(), creators, 1, resolution).ConfigureAwait(false);
                    break;
            }
        }
    }
}
