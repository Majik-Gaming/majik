using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 121.2, 614.6, 614.11a, 608.2c. Draw, then branch on how many cards this instruction actually
    /// drew for its player, including the draws a replacement instructed that player to make instead.</summary>
    public sealed record DrawThen(Draw Drawing, int MinimumDrawn, EffectDef? Then = null,
        EffectDef? Otherwise = null) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds =>
            Drawing.EventAmountNeeds | (Then?.EventAmountNeeds ?? TriggerOffer.None) | (Otherwise?.EventAmountNeeds ?? TriggerOffer.None);
        internal override IEnumerable<LinkDef> Links => (Then?.Links ?? []).Concat(Otherwise?.Links ?? []);
        internal override string? SelfWords => Then?.SelfWords ?? Otherwise?.SelfWords;
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Then?.CausesWatchedAction(trigger) == true || Otherwise?.CausesWatchedAction(trigger) == true;

        internal override bool ContainsModalChoice => Then?.ContainsModalChoice == true || Otherwise?.ContainsModalChoice == true;
        internal override bool ReadsAnnouncedX =>
            Drawing.ReadsAnnouncedX || Then?.ReadsAnnouncedX == true || Otherwise?.ReadsAnnouncedX == true;
        internal override bool ReadsCastSpellPower => Then?.ReadsCastSpellPower == true || Otherwise?.ReadsCastSpellPower == true;
        internal override BotIntent Intent => BotIntent.Draw | BotIntent.CardAdvantage
            | (Then?.Intent ?? BotIntent.None) | (Otherwise?.Intent ?? BotIntent.None);

        public override bool DrawsAnnouncedX() =>
            Drawing.DrawsAnnouncedX() || Then?.DrawsAnnouncedX() == true || Otherwise?.DrawsAnnouncedX() == true;

        public override bool TakesLife() => Then?.TakesLife() == true || Otherwise?.TakesLife() == true;

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            Math.Min(Then?.LifeChange(probe, player) ?? 0, Otherwise?.LifeChange(probe, player) ?? 0);

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            Drawing.CardsTakenFromLibrary(probe, player)
            + Math.Max(Then?.CardsTakenFromLibrary(probe, player) ?? 0, Otherwise?.CardsTakenFromLibrary(probe, player) ?? 0);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Drawing.SourceIn(writer) is not { } drawing) return null;
            var then = Then?.SourceIn(writer);
            var otherwise = Otherwise?.SourceIn(writer);
            if (Then is not null && then is null || Otherwise is not null && otherwise is null) return null;
            return $"new EffectDef.DrawThen({drawing}, {DefinitionLiterals.Number(MinimumDrawn)}, {then ?? "null"}, {otherwise ?? "null"})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            var resolution = context.Resolution;
            var receipt = new DrawReceipt(player, resolution.DrawReceipt);
            await Fx.DrawCardsAsync(player, Drawing.Count.Evaluate(context), resolution.WithDrawReceipt(receipt)).ConfigureAwait(false);
            if (player.HasLost) return;
            var next = receipt.Count >= MinimumDrawn ? Then : Otherwise;
            if (next is not null) await next.Resolve(context).ConfigureAwait(false);
        }
    }
}
