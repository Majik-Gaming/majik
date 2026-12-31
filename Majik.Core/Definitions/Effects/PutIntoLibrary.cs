using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Put a named permanent or graveyard card into its owner's library (CR 400.3, 401.7, 608.2b).
    /// A death trigger names the exact object the source became in its graveyard (CR 400.7e).</summary>
    public sealed record PutIntoLibrary(Affected Who, LibraryPlace Where) : EffectDef
    {
        public bool DepartedSource { get; init; }
        public bool SaysYourLibrary { get; init; }

        internal override string? SelfWords => Who.SelfWords;
        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override TriggerOffer EventAmountNeeds => Where.Depth?.EventAmountOffer ?? TriggerOffer.None;
        internal override bool ReadsAnnouncedX => Where.Depth == QuantityDef.AnnouncedX;
        internal override BotIntent Intent => BotIntent.Bounce;
        internal override bool HasInstructionValue => true;

        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            candidate is ICard card ? LibraryMoveWorth.For(game, card, Where.Position) : null;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp)
        {
            var permanent = Who switch
            {
                Affected.ThisObject => source as Permanent,
                Affected.AttachedHost => Affected.AttachedHost.Of(source),
                _ => null,
            };
            return permanent is not null && givesUp?.Invoke(permanent) != true ? LibraryMoveWorth.For(game, permanent, Where.Position) : 0;
        }

        internal override (ObjectFilter Filter, int Count)? MustReturn(IReadOnlyList<TargetSpec> targets) =>
            Who is Affected.Target && targets is [{ Min: > 0, Filter: ZoneSelector { Zone: Zones.ZoneType.Battlefield } aimed } spec]
                ? (aimed.Filter, spec.Min) : null;

        /// <summary>Whether a move its controller may decline (CR 603.5) would cost them more than it gains: their own chosen
        /// card, or an opponent's put back on top. The answer a bot reads.</summary>
        internal bool CostsItsController(EffectContext context)
        {
            var you = context.Controller;
            if (you.Game is not { } live) return false;
            var game = new Game.GameContext(you, live.Players, you, live.TurnNumber, live.CurrentStep, live.Services.Stack);
            if (DepartedSource)
                return context.DepartedSourceInGraveyard() is { } arrived && LibraryMoveWorth.For(game, arrived, Where.Position) < 0;
            return Who is Affected.Target && Who.Resolve(context) is { Count: > 0 } picks
                && picks.All(pick => InstructionTargetValue(game, pick) is not > 0);
        }

        public override RecipientChange? DescribeRecipientChange() => DepartedSource
            ? null : new(Who, Helps: false, Temporary: false);

        public override CastMoment? DescribeCastMoment() => new(CastNeed.OpposingOrThreatened, Who);

        internal override string? OptionalQuestion(IReadOnlyList<TargetSpec> targets)
        {
            var renderer = Grammar.Engine.Start();
            renderer.UseTargets(targets);
            return PutIntoLibraryRow.Print(this, renderer);
        }

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who || Where.SourceIn(writer) is not { } where) return null;
            var options = DepartedSource ? " { DepartedSource = true }" : SaysYourLibrary ? " { SaysYourLibrary = true }" : "";
            return $"new EffectDef.PutIntoLibrary({who}, {where}){options}";
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            if (DepartedSource)
            {
                var arrived = context.DepartedSourceInGraveyard();
                return Where.PutAsync(context, arrived is null ? [] : [arrived], context.SourceCard?.Owner);
            }
            // "Shuffle [this spell] into its owner's library": the card leaves the stack for its owner's library and is
            // shuffled as the spell finishes (CR 608.2n). A copy is no card, and a card cast with flashback is exiled
            // instead (CR 702.34a): the library is still shuffled (CR 701.24c).
            if (Where.Position == LibraryPosition.Shuffled && Who is Affected.ThisObject && context.Source is null
                && context.Resolution.SourceCard is Card resolving)
            {
                if (context.Resolution.ResolvingSpellCopy is not null)
                    Zones.LibraryShuffle.ShuffleLibrary(context.Controller, "put-into-library");
                else if (resolving.Owner is { } owner && context.Controller.Game?.Services.Stack.CurrentlyResolving
                    is Spells.Spell { ExileWhenLeavesStack: true } spell && ReferenceEquals(spell.Card, resolving))
                    Zones.LibraryShuffle.ShuffleLibrary(owner, "put-into-library");
                else resolving.MarkShuffleIntoLibraryOnResolution();
                return ValueTask.CompletedTask;
            }
            var picks = Who.Resolve(context);
            var sourceOwner = Where.Position == LibraryPosition.Shuffled && Who is Affected.ThisObject
                ? context.SourceCard?.Owner : null;
            return picks.Count == 0 && sourceOwner is null ? ValueTask.CompletedTask
                : Where.PutAsync(context, [.. picks.OfType<ICard>()], sourceOwner);
        }
    }
}
