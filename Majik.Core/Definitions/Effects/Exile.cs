using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Exile [who]" (CR 406.1, 701.13a): each permanent named that is still on the battlefield is exiled, all of
    /// them at the same time (CR 603.10a). Indestructible does not stop it (CR 702.12b), and a zone-change replacement
    /// applies (CR 614.1). The targets are rechecked before this reads them (CR 608.2b).</summary>
    public sealed record Exile(Affected Who) : EffectDef
    {
        internal override int? JoinedTargetSlot => (Who as Affected.Target)?.Slot;

        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(Loses: Names(Who, itself), 0, 0, 0);

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        /// <summary>CR 607.2a — another ability of the same face reads "the exiled card": each card this exiles is linked
        /// to the object the ability is from. False links nothing and costs nothing.</summary>
        public bool ForLinked { get; init; }

        /// <summary>CR 610.3: the printed reference to the source whose departure ends the exile.
        /// Null denotes exile without a duration.</summary>
        public string? UntilSourceLeaves { get; init; }

        /// <summary>The second of two separately printed targets is exiled only by choice
        /// and only if the controller cast the spell in their main phase (CR 608.2c–d, 707.10).</summary>
        internal bool MayExileSecondInOwnMain { get; init; }

        internal override EffectDef WithExileRecorded(bool recorded) => this with { ForLinked = recorded };
        internal override bool RecordsExile => ForLinked;
        internal override string? SelfWords => UntilSourceLeaves ?? Who.SelfWords;
        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var fields = ForLinked ? new List<string> { "ForLinked = true" } : [];
            if (MayExileSecondInOwnMain) fields.Add("MayExileSecondInOwnMain = true");
            if (UntilSourceLeaves is not null) fields.Add($"UntilSourceLeaves = {writer.Self(UntilSourceLeaves)}");
            var suffix = fields.Count == 0 ? "" : $" {{ {string.Join(", ", fields)} }}";
            return $"new EffectDef.Exile({who}){suffix}";
        }
        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target && targets is [var target] ? "exile " + target.Description : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override Affected.Each? Removes => Who as Affected.Each;
        internal override BotIntent Intent => Who is Affected.Each ? BotIntent.Wrath : BotIntent.Removal;
        internal override bool HasInstructionValue => Who is Affected.AttachedHost;

        internal override AttachedHostActionWorth.Action? HostAction =>
            HasInstructionValue ? AttachedHostActionWorth.Action.Exile : null;

        internal override int CoinFlipPositionValue(Game.GameContext game, ICard source) =>
            Who is Affected.ThisObject && source is Permanent own ? -SacrificeTradePolicy.GiveUpValue(own) : 0;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            HasInstructionValue ? AttachedHostActionWorth.For(game, source, AttachedHostActionWorth.Action.Exile, givesUp) : 0;

        internal override void ProjectSequenceWorth(ref SequenceWorth worth) => worth.Add(this);

        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: false);

        internal override ValueTask Resolve(EffectContext context) =>
            MayExileSecondInOwnMain && Who is Affected.TargetGroup { Slots: [var first, var second] }
                ? ExileInOrder(context, first, second)
                : ExilePermanents(OnTheBattlefield(Who, context), context);

        private ValueTask ExilePermanents(IReadOnlyList<ICard> permanents, EffectContext context) =>
            permanents.Count == 0 ? ValueTask.CompletedTask
            : UntilSourceLeaves is not null
                ? ExileUntilSourceLeaves.ExilePermanentsAsync(context.Resolution, context.Source, permanents, ForLinked)
            : ForLinked && context.Source is Card source
                ? ExileAndLink(permanents, source, context)
                : Fx.MoveToExileAsync(permanents, context.Resolution);

        private async ValueTask ExileInOrder(EffectContext context, int first, int second)
        {
            var resolution = context.Resolution;
            var optional = context.Target(second) as Permanent;
            var original = optional?.Ref;
            // CR 608.2c: each sentence is a separate zone-change event.
            if (context.Target(first) is Permanent { IsPresentOnBattlefield: true } required)
                await ExilePermanents([required], context).ConfigureAwait(false);
            if (!resolution.CastDuringControllersMainPhase || optional is not { IsPresentOnBattlefield: true }
                || optional.Ref != original) return;

            var you = context.Controller;
            if (await resolution.Decisions.Ask(Offer(), resolution.Ct).ConfigureAwait(false) && StillThere())
                await ExilePermanents([optional], context).ConfigureAwait(false);

            bool StillThere() => optional.IsPresentOnBattlefield && optional.Ref == original;

            YesNo Offer()
            {
                var side = optional.Controller ?? optional.Owner;
                var intent = side is not null && (side == you || you.Game?.AreOpponents(you.Id, side.Id) == false)
                    ? BotIntent.BenefitsOpponent : BotIntent.Removal;
                return new YesNo(you, resolution.ForObject(new DecisionContext(DecisionReason.May, $"Exile {optional.Name}?")
                {
                    View = resolution.Game,
                    Intent = intent,
                    SourceName = context.SourceName,
                }))
                {
                    // CR 800.4a: a departure can take this target away while the offer is open.
                    RebuildAfterDeparture = _ => StillThere() ? Offer() : null,
                };
            }
        }

        // CR 607.2a: linked to the object the ability is from, even one that has left since (CR 608.2h).
        private static async ValueTask ExileAndLink(IReadOnlyList<ICard> permanents, Card source, EffectContext context)
        {
            foreach (var card in await ExileAndReturn.ExileAsync(permanents, context.Resolution).ConfigureAwait(false))
                context.Resolution.RecordExiledWith(source, card);
        }
    }
}
