using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Zones;
using Majik.Core.Spells;
using Majik.Core.Stack;

namespace Majik.Core.Definitions;

/// <summary>How a second instruction names the target whose controller it means: "its controller", or "that creature's
/// controller". The words differ; the player does not (CR 608.2c).</summary>
public enum TargetNoun
{
    Its,
    Artifact,
    Creature,
    Enchantment,
    Land,
    Permanent,
    Planeswalker,
    ThatPlayer,
}

public abstract partial record EffectDef
{
    /// <summary>
    /// Performs one instruction, then gives the named target's controller a targetless instruction.
    /// Use the controller of the original battlefield object, using last known information if that
    /// object left. Replacing the first instruction doesn't stop the rider (CR 608.2b, 608.2c, 608.2h).
    /// <para>The rider is that player's own instruction: they create, gain, lose or search. Damage is the exception: the
    /// spell deals it to them (CR 120.7), so its "you" stays and the player is named as <see cref="Affected.ChosenPlayer"/>.
    /// "Life equal to its power" (<see cref="QuantityDef.TargetPower"/>) reads the power the target had as it left
    /// (CR 608.2h), and no life is lost for a power below zero (CR 119.1b, 107.1b).</para>
    /// </summary>
    public sealed record ThenForTargetController(int Slot, EffectDef First, EffectDef Rider) : EffectDef
    {
        /// <summary>The words that name the target.</summary>
        public TargetNoun Noun { get; init; }

        /// <summary>The rider names the original controller of the resolving spell or ability (CR 109.5).</summary>
        public bool ForCaster { get; init; }

        internal override TriggerOffer EventAmountNeeds => First.EventAmountNeeds | Rider.EventAmountNeeds;

        // A target request says what happens to the target; the rider is done to its controller (CR 608.2c), so a life
        // gain or a token there must not turn a bot's removal on its own side.
        internal override BotIntent Intent => First.Intent;
        internal override IEnumerable<LinkDef> Links => First.Links.Concat(Rider.Links);
        internal override string? SelfWords => First.SelfWords ?? Rider.SelfWords;
        internal override bool ReadsAnnouncedX => First.ReadsAnnouncedX || Rider.ReadsAnnouncedX;
        internal override StackTargetOperations StackOperationsAt(int slot) => First.StackOperationsAt(slot);
        internal override bool ReadsCastSpellPower => First.ReadsCastSpellPower || Rider.ReadsCastSpellPower;
        internal override IEnumerable<EffectDef> InnerEffects => [First, Rider];

        public override RecipientChange? DescribeRecipientChange() => First.DescribeRecipientChange();

        // The rider is the target's controller's, who is not known until a target is.
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            First.CardsTakenFromLibrary(probe, player);

        public override bool TakesLife() => First.TakesLife();

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            First.LifeChange(probe, player);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            First.SourceIn(writer) is { } first && Rider.SourceIn(writer) is { } rider
                ? $"new EffectDef.ThenForTargetController({DefinitionLiterals.Number(Slot)}, {first}, {rider})"
                    + (ForCaster ? " { ForCaster = true }" : Noun == TargetNoun.Its ? "" : $" {{ Noun = TargetNoun.{Noun} }}")
                : null;

        private static QuantityDef? TokenCount(EffectDef rider) => rider switch
        {
            CreateCreatureTokens creature => creature.Count,
            CreatePredefinedTokens predefined => predefined.Count,
            _ => null,
        };

        internal QuantityDef? TargetTokenCount() => TokenCount(Rider) is { ReadsTargetSlot: true } count ? count : null;

        private EffectDef FixedRider(int value) => Rider switch
        {
            CreateCreatureTokens creature => creature with { Count = QuantityDef.Of(value) },
            CreatePredefinedTokens predefined => predefined with { Count = QuantityDef.Of(value) },
            _ => Rider.WithFixedLifeQuantity(value),
        };

        internal override async ValueTask Resolve(EffectContext context)
        {
            var aimed = context.Target(Slot);
            if (aimed is ISpell && ForCaster && TargetTokenCount() is QuantityDef.TargetSpellManaValue spellValue)
            {
                // The stack object keeps its announced X until it is removed. The batch is independent of the counter.
                var count = spellValue.Evaluate(context);
                await First.Resolve(context).ConfigureAwait(false);
                await FixedRider(count).Resolve(context).ConfigureAwait(false);
                return;
            }
            if (aimed is IStackObject stackTarget)
            {
                var caster = stackTarget.Controller;
                await First.Resolve(context).ConfigureAwait(false);
                await Rider.Resolve(context.ForTargetlessPlayer(caster)).ConfigureAwait(false);
                return;
            }
            if (aimed is not Permanent { IsPresentOnBattlefield: true } target) return;
            if (First is ReturnToOwnersHand && !ForCaster)
            {
                var owner = target.Owner;
                await First.Resolve(context).ConfigureAwait(false);
                if (owner is not null) await Rider.Resolve(context.ForTargetlessPlayer(owner)).ConfigureAwait(false);
                return;
            }

            var reference = target.Ref;
            var before = target.Controller;
            var amount = Rider.LifeQuantity ?? TargetTokenCount();
            var captured = amount?.ReadsTargetSlot == true ? amount.Evaluate(context) : 0;
            await First.Resolve(context).ConfigureAwait(false);
            var stayed = target.Ref == reference && target.IsPresentOnBattlefield;
            var left = stayed ? null : target.Memory?.Of(reference);
            var controller = ForCaster ? context.Controller : stayed ? target.Controller : left?.Controller ?? before;
            if (controller is null) return;
            var rider = Rider;
            if (amount is not null)
            {
                // Read "you control" with the original controller, and "it" in the original target slot (CR 608.2h).
                var value = stayed || !amount.ReadsTargetSlot ? amount.Evaluate(context)
                    : (left is null ? null : amount.FromLastTargetView(left)) ?? captured;
                rider = FixedRider(value);
            }
            var chosen = context.WithChosenPlayer(controller);
            await rider.Resolve(rider is DealDamage ? chosen : chosen.ForTargetlessPlayer(controller)).ConfigureAwait(false);
        }
    }
}
