using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Abilities;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Exile it. If you do, ..." (CR 608.2c): the second instruction is done only when the first one moved the
    /// ability's own source off the battlefield. A source that left and returned is a new object (CR 400.7): it is not
    /// exiled and nothing follows. "Exile target creature. If you do, ..." asks the same of the target: what follows is
    /// done only when that permanent was exiled, whether or not the source is still there (CR 608.2h).</summary>
    public sealed record IfYouDo(Exile Act, EffectDef Then) : EffectDef
    {
        private bool Aimed => Act.Who is Affected.Target;

        internal override IEnumerable<EffectDef> InnerEffects => Aimed ? [Act, Then] : [Then];

        internal override TriggerOffer EventAmountNeeds => Act.EventAmountNeeds | Then.EventAmountNeeds;

        internal override string? SelfWords => Then.SelfWords;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Act.SourceIn(writer) is { } act && Then.SourceIn(writer) is { } then ? $"new EffectDef.IfYouDo({act}, {then})" : null;

        internal override IEnumerable<LinkDef> Links => Act.Links.Concat(Then.Links);

        // An aimed exile is picked and offered as the removal it is.
        internal override Cards.BotIntent Intent => Aimed ? Act.Intent : Then.Intent;

        public override RecipientChange? DescribeRecipientChange() => Aimed ? Act.DescribeRecipientChange() : null;

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) => Act.OptionalQuestion(targets);

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Players.Player player) =>
            Then.CardsTakenFromLibrary(probe, player);

        public override int LifeChange(LibraryTakeProbe probe, Players.Player player) => Then.LifeChange(probe, player);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (Act.Who is Affected.Target aimed)
            {
                if (context.Target(aimed.Slot) is not Permanent { IsPresentOnBattlefield: true } target) return;
                await Act.Resolve(context).ConfigureAwait(false);
                if (target.Zone != Zones.ZoneType.Exile) return;
                await Then.Resolve(context).ConfigureAwait(false);
                return;
            }
            if (context.Source is not Permanent { IsPresentOnBattlefield: true } source
                || !resolution.SourceIsStillThatPermanent(source)) return;
            await Act.Resolve(context).ConfigureAwait(false);
            // It could not be exiled and is still there: nothing was done.
            if (ResolutionContext.IsRetainedPermanent(source, resolution.SourceObject)) return;
            await Then.Resolve(context).ConfigureAwait(false);
        }
    }
}
