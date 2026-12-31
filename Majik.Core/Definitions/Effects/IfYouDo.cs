using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Abilities;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Exile it. If you do, ..." (CR 608.2c): the second instruction is done only when the first one moved the
    /// ability's own source off the battlefield. A source that left and returned is a new object (CR 400.7): it is not
    /// exiled and nothing follows.</summary>
    public sealed record IfYouDo(Exile Act, EffectDef Then) : EffectDef
    {
        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Then.CausesWatchedAction(trigger);

        internal override TriggerOffer EventAmountNeeds => Act.EventAmountNeeds | Then.EventAmountNeeds;

        internal override string? SelfWords => Then.SelfWords;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Act.SourceIn(writer) is { } act && Then.SourceIn(writer) is { } then ? $"new EffectDef.IfYouDo({act}, {then})" : null;

        internal override IEnumerable<LinkDef> Links => Act.Links.Concat(Then.Links);

        internal override Cards.BotIntent Intent => Then.Intent;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Players.Player player) =>
            Then.CardsTakenFromLibrary(probe, player);

        public override int LifeChange(LibraryTakeProbe probe, Players.Player player) => Then.LifeChange(probe, player);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            if (context.Source is not Permanent { IsPresentOnBattlefield: true } source
                || !resolution.SourceIsStillThatPermanent(source)) return;
            await Act.Resolve(context).ConfigureAwait(false);
            // It could not be exiled and is still there: nothing was done.
            if (ResolutionContext.IsRetainedPermanent(source, resolution.SourceObject)) return;
            await Then.Resolve(context).ConfigureAwait(false);
        }
    }
}
