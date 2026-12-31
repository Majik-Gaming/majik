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

    internal virtual int RepeatedAttackRewardValue => 1;

    internal virtual ValueTask CreateForAttackers(ResolutionContext resolution, IEnumerable<Player> creators) =>
        ValueTask.CompletedTask;

    /// <summary>Gives the controller the reward first, then repeats it for each opponent still attacking the
    /// recorded defender (CR 508.6, 608.2c/e). Each player applies their own replacements (CR 111.2, 614.16).</summary>
    public sealed record AttackedPlayerRewards(EffectDef Creation) : EffectDef
    {
        private static readonly Affected.OpponentsAttackingThatPlayer Attackers = new();

        internal static bool CanRepeat(EffectDef effect) => effect.CanRepeatForAttackers
            || effect is Draw { NamesYou: true, Count: QuantityDef.Fixed { Value: > 0 } }
                or GainLife { Who: null or Drawers.You, Amount: QuantityDef.Fixed { Value: > 0 } };

        internal override IEnumerable<EffectDef> InnerEffects => [Creation];

        internal override BotIntent Intent => Creation is Draw ? BotIntent.Draw : Creation is GainLife ? BotIntent.Heal : BotIntent.Token;
        internal override TriggerOffer EventAmountNeeds => Creation.EventAmountNeeds;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Creation is Draw { Count: QuantityDef.Fixed draw } && Receives(probe, player) ? draw.Value : 0;

        public override bool TakesLife() => Creation.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Creation is GainLife { Amount: QuantityDef.Fixed gain } && Receives(probe, player)
                ? player.PreviewLifeGain(gain.Value) : 0;

        private static bool Receives(LibraryTakeProbe probe, Player player) =>
            player == probe.Controller || Attackers.Resolve(probe.Context()).Contains(player);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            CanRepeat(Creation) && Creation.SourceIn(writer) is { } creation
                ? $"new EffectDef.AttackedPlayerRewards({creation})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (!CanRepeat(Creation)) return;
            await Creation.Resolve(context).ConfigureAwait(false);
            var recipients = Attackers.Resolve(context);
            if (recipients.Count == 0 || !context.Controller.IsInGame) return;

            var resolution = context.Resolution;
            var creators = EachPlayer.Of(resolution).Where(recipients.Contains);
            if (Creation is Draw { Count: QuantityDef.Fixed draw })
                foreach (var player in creators)
                    await Fx.DrawCardsAsync(player, draw.Value, resolution).ConfigureAwait(false);
            else if (Creation is GainLife { Amount: QuantityDef.Fixed gain })
            {
                using var change = Fx.ChangeTogether(context.Controller);
                foreach (var player in creators) Fx.GainLife(player, gain.Value);
            }
            else
                await Creation.CreateForAttackers(resolution, creators).ConfigureAwait(false);
        }
    }
}
