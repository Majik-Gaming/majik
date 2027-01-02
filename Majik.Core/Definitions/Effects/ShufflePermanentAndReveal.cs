using Majik.Core.Cards;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The owner shuffles a permanent into their library, reveals their top card and puts it onto
    /// the battlefield if it is a permanent card (CR 110.4a, 608.2c, 701.20a, 701.24c).</summary>
    public sealed record ShufflePermanentAndReveal(Affected.Target Who) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Removal;
        internal override bool MovesTargetOffBattlefield(int slot) => Who.Slot == slot;
        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: false);

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Who.Resolve(context).FirstOrDefault() is not Permanent { IsPresentOnBattlefield: true } permanent)
                return;

            var resolution = context.Resolution;
            var owner = await LibraryShuffle.ShuffleIntoOwnersLibraryAsync(permanent, resolution, context.SourceName)
                .ConfigureAwait(false);
            if (owner is null) return;

            // A token can be in the library until the next SBA. It is never a card (CR 111.6, 704.5d).
            var top = owner.Zones.Library.GetCards().FirstOrDefault(card => card is not Permanent { IsToken: true });
            if (top is null) return;

            using var showing = RevealAndChoose.ShowLibraryCards(owner, [top], context.SourceName, reveals: true);
            if (CurrentCharacteristics.IsPermanentCard(top))
                await ZoneService.PutOntoBattlefieldAsync(top, owner, resolution).ConfigureAwait(false);
        }
    }
}
