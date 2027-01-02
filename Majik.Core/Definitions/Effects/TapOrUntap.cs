using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 608.2b–d, 701.26a–b. The controller decides how to change one legal permanent on resolution.</summary>
    public sealed record TapOrUntap(Affected Who) : EffectDef
    {
        internal const string Decline = "Do nothing";

        internal override int? JoinedTargetSlot => (Who as Affected.Target)?.Slot;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        internal override Affected PermanentForFollowingStep() => Who;

        internal override string PermanentStepWords(string subject, bool continues) => "you may tap or untap " + subject;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.TapOrUntap({who})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Who.Resolve(context) is not [Permanent { IsPresentOnBattlefield: true } target]) return;
            var player = context.Controller;
            var resolution = context.Resolution;
            if (resolution.DecisionsOf(player) is not { } decisions) return;
            var reference = target.Ref;

            bool StillPossible() => player.IsInGame && decisions.IsSeated(player)
                && target.IsPresentOnBattlefield && target.Ref == reference;

            ChooseOne<string> Offer() => new(player, resolution.ForObject(new TapOrUntapWorth.Offer(target)
                { View = resolution.Game?.AsSeenBy(player) }),
                [target.IsTapped ? "Untap" : "Tap", Decline])
            {
                Suggested = Decline,
                RebuildAfterDeparture = _ => StillPossible() ? Offer() : null,
            };

            if (!StillPossible()) return;
            var answer = await decisions.Ask(Offer(), resolution.Ct).ConfigureAwait(false);
            if (!StillPossible()) return;
            if (answer == "Tap" && !target.IsTapped) await new Tap(Who).Resolve(context).ConfigureAwait(false);
            if (answer == "Untap" && target.IsTapped) await new Untap(Who).Resolve(context).ConfigureAwait(false);
        }
    }
}
