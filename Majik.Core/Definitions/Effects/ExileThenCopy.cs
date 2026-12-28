using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Exile a target and copy the permanent as it was on the battlefield (CR 608.2b, 608.2h, 707.2).
    /// A replacement of the move still leaves the copy instruction to do (CR 608.2c, 614.6).</summary>
    internal sealed record ExileThenCopy(Exile ExileStep, CreateTokenCopies Copy) : EffectDef
    {
        internal override BotIntent Intent => ExileStep.Intent;
        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => view.TokenCopies(this);
        internal override (CreateTokenCopies Copies, bool Exiles)? DescribeTokenCopies() => (Copy, true);
        internal override TriggerOffer EventAmountNeeds => ExileStep.EventAmountNeeds | Copy.EventAmountNeeds;
        internal override bool ReadsAnnouncedX => Copy.ReadsAnnouncedX;
        public override RecipientChange? DescribeRecipientChange() => ExileStep.DescribeRecipientChange();

        // Entry triggers are separate instructions (CR 603.2).
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) => 0;
        public override bool TakesLife() => false;
        public override int LifeChange(LibraryTakeProbe probe, Player player) => 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            ExileStep.SourceIn(writer) is { } exile && Copy.SourceIn(writer) is { } copy
                ? $"new EffectDef.ExileThenCopy({exile}, {copy})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Copy.Of.Resolve(context) is not { Original: { IsPresentOnBattlefield: true } original }) return;
            var controller = original.Controller;
            var copied = CopyEffects.CopiableValuesOf(original, Copy.Except?.ToExceptions());
            await ExileStep.Resolve(context).ConfigureAwait(false);
            await Copy.Create(context, copied, controller).ConfigureAwait(false);
        }
    }
}
