using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Regenerate [who]" (CR 701.19a): each permanent named that is still on the battlefield gets one regeneration
    /// shield, a replacement of its next destruction this turn (CR 614.8). The one way a definition or a card read from its
    /// text makes a shield. The source that has left, or is a new object since, is not named (CR 400.7).</summary>
    public sealed record Regenerate(Affected Who) : EffectDef
    {
        public override CastMoment? DescribeCastMoment() => new(CastNeed.ThreatenedOwn, Who);

        public override RecipientChange? DescribeRecipientChange() => Who is Affected.AttachedHost
            ? new(Who, Helps: true, Temporary: true) : null;

        internal override string? SelfWords => Who.SelfWords;
        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.Regenerate({who})" : null;
        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override BotIntent Intent => BotIntent.Protection;

        internal override bool HasInstructionValue => true;

        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            candidate is Permanent permanent ? RegenerationWorth.For(game, permanent) : null;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Who is Affected.Each each ? RegenerationWorth.ForGroup(game, each, givesUp)
            : RegenerationWorth.ForSource(game, Who, source, givesUp);

        internal override ValueTask Resolve(EffectContext context)
        {
            foreach (var pick in Who.Resolve(context))
                if (pick is Permanent { IsPresentOnBattlefield: true } permanent)
                    permanent.AddRegenerationShield();
            return ValueTask.CompletedTask;
        }
    }
}
