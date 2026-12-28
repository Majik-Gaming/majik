using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Destroy a target permanent and give its last controller the immediate option to cast the first
    /// nonland card exiled from their library (CR 701.8, 614.6, 608.2g–h, 118.9).</summary>
    [CastsWhileResolving]
    public sealed record DestroyThenExileUntilNonland(Affected.Target Who) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Removal;
        internal override IEnumerable<LinkDef> Links => Who.Links;

        public override RecipientChange? DescribeRecipientChange() =>
            new(Who, Helps: false, Temporary: false, Destroys: true, OffersControllerAFreeSpell: true);

        internal override string? SourceIn(DefinitionSourceWriter writer) => Who.SourceIn(writer) is { } who
            ? $"new EffectDef.DestroyThenExileUntilNonland({who})"
            : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Who.Resolve(context).FirstOrDefault() is not Permanent { IsPresentOnBattlefield: true } target) return;
            var original = target.Ref;
            var resolution = context.Resolution;
            var moves = await Fx.DestroyAndReportAsync([target], resolution).ConfigureAwait(false);
            if (moves is not [{ From: ZoneType.Battlefield, Original: var departed, ControllerBeforeDeparture: { } controller }]
                || departed != original) return;

            await ExileFromLibraryUntil.RunAsync(controller, resolution, ExileFromLibraryUntil.Nonland, async (found, _) =>
            {
                await new ResolvingCastOffer(controller, EffectCast.WithoutPaying())
                    .FromExileAsync(resolution, found, found.Ref, context.SourceName).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
    }
}
