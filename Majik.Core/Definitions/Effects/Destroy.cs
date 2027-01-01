using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Destroy [who]" (CR 701.8a): each permanent named that is still on the battlefield goes to its owner's
    /// graveyard, all of them at the same time (CR 603.10a). Indestructible permanents stay (CR 702.12b), and a
    /// regeneration shield or a zone-change replacement applies (CR 701.19, 614.1) unless it
    /// <see cref="CantBeRegenerated"/> (CR 701.19c). The targets are rechecked before this reads them (CR 608.2b).</summary>
    public sealed record Destroy(Affected Who) : EffectDef
    {
        internal override int? JoinedTargetSlot => (Who as Affected.Target)?.Slot;

        internal override Players.Agents.BotPolicies.AimPrice PriceOfAim(object aimed, bool itself, bool optional, int side) =>
            new(Loses: Names(Who, itself)
                && !(aimed is Permanent permanent && Combat.CombatAbilities.HasIndestructible(permanent)), 0, 0, 0);

        internal override int? CombatHitTargetValue(object target, Players.Player controller) =>
            target is Permanent permanent && !Combat.CombatAbilities.HasIndestructible(permanent)
                ? (CardData.ContextOpponents.AreOpposed(controller, permanent.Controller) ? 1 : -1)
                    * Players.Agents.SacrificeTradePolicy.Value(permanent)
                : 0;

        internal override int CoinFlipPositionValue(Game.GameContext game, ICard source)
        {
            if (Who is not Affected.Each group) return 0;
            var value = 0;
            foreach (var seat in game.AllPlayers)
            foreach (var card in seat.Zones.Battlefield.CardsView)
            {
                if (card is Permanent permanent && group.Includes(permanent, game.Self, source as Permanent)
                    && CombatHitTargetValue(permanent, game.Self) is { } worth && worth != 0
                    && !Players.Agents.SacrificeSituation.IsDoomed(permanent))
                    value += worth;
            }
            return value;
        }

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        public override XGroup? DescribeXGroup() => Who is Affected.Each { ManaValue: { AtLeast: false } bound } each
            && bound.Value == QuantityDef.AnnouncedX
                ? new XGroup(each, bound.Exactly ? XGroupTakes.DestroyByExactManaValue : XGroupTakes.DestroyByManaValue)
                : null;

        /// <summary>"They can't be regenerated.": a regeneration shield neither saves a permanent nor is used up.</summary>
        public bool CantBeRegenerated { get; init; }

        /// <summary>"... if it has mana value 2 or less": the permanent is a legal target whatever its mana value, and is
        /// destroyed only if the bound admits it as the instruction is done (CR 115.1, 202.3, 608.2c, 608.2h). The bound
        /// is a printed number.</summary>
        public ManaValueBound? OnlyWithManaValue { get; init; }

        internal override string? SelfWords => Who.SelfWords;
        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var riders = new List<string>();
            if (CantBeRegenerated) riders.Add("CantBeRegenerated = true");
            if (OnlyWithManaValue is { } only)
            {
                if (only.SourceIn(writer) is not { } bound) return null;
                riders.Add($"OnlyWithManaValue = {bound}");
            }
            var rider = riders.Count > 0 ? $" {{ {string.Join(", ", riders)} }}" : "";
            return $"new EffectDef.Destroy({who}){rider}";
        }

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target && targets is [var target] ? "destroy " + target.Description : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override Affected.Each? Removes => Who as Affected.Each;
        internal override BotIntent Intent => Who is Affected.Each ? BotIntent.Wrath : BotIntent.Removal;
        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: false, Temporary: false, Destroys: true);

        internal override ValueTask Resolve(EffectContext context)
        {
            var permanents = OnTheBattlefield(Who, context);
            if (OnlyWithManaValue is { Value.Printed: { } value } only)
                permanents.RemoveAll(card => !only.Admits(((Permanent)card).GetEffectiveManaValue(), value));
            return permanents.Count == 0
                ? ValueTask.CompletedTask
                : Fx.MoveToGraveyardAsync(permanents,
                    CantBeRegenerated ? ZoneMoveReason.DestroyNoRegeneration : ZoneMoveReason.Destroy, context.Resolution);
        }
    }

    /// <summary>Destroy the selected permanents, then put one counter on the original source for each departure committed
    /// by that destruction (CR 400.7, 608.2c, 614.6, 701.8a). The source may itself have been destroyed.</summary>
    public sealed record DestroyAndPutCountersOnSelf(Affected.Each Who, CounterType Counter) : EffectDef
    {
        internal override string? SelfWords => Who.SelfWords;
        internal override IEnumerable<LinkDef> Links => Who.Links;
        internal override Affected.Each Removes => Who;
        internal override BotIntent Intent => BotIntent.Wrath;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var results = await Fx.DestroyAndReportAsync(OnTheBattlefield(Who, context), resolution).ConfigureAwait(false);
            var count = results.Count;
            if (count > 0 && resolution.Source is { } source && resolution.SourceIsStillThatPermanent(source))
                CountersService.Add(source, Counter, count, putBy: resolution.Controller);
        }
    }

    // The permanents named that are still on the battlefield, picked once for the whole instruction (CR 608.2c, 608.2h).
    private static List<ICard> OnTheBattlefield(Affected who, EffectContext context)
    {
        var permanents = new List<ICard>();
        foreach (var pick in who.Resolve(context))
            if (pick is Permanent { IsPresentOnBattlefield: true } permanent)
                permanents.Add(permanent);
        return permanents;
    }
}
