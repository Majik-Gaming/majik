using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Rules;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    [Flags]
    internal enum AssignmentWording
    {
        Default = 0,
        ThoseCards = 1,
        Other = 2,
        Bare = 4,
        Inline = 8,
        Then = 16,
    }

    internal enum TopTake { Numbered, All, Any, Capped, Slots, Optional, ChosenKind, RequiredOne }
    internal enum BattlefieldEntry { Untapped, Tapped, Attacking }
    internal enum TopHandSlot { None, BeforeEntry, WithEntry, IfNoEntry }
    internal enum TopHandReference { It, Them, ThoseCards, RevealedCards }

    /// <summary>Reserve cards for their printed destination, then move the printed complement in the same event, or after it when it is a sentence of its own
    /// (CR 603.2c, 608.2c, 609.3). The look and keep amounts are determined as this instruction begins (CR 608.2h).</summary>
    internal sealed record LookAssignments(QuantityDef Count, QuantityDef? Keep, LookRemainder Remainder) : EffectDef
    {
        internal AssignmentWording Wording { get; init; }
        internal bool UpTo { get; init; }
        internal bool Domain { get; init; }
        internal bool Reveal { get; init; }
        internal CostSpellFilter? Kind { get; init; }
        internal TopTake Take { get; init; }
        internal Seq<CostSpellFilter> Kinds { get; init; }
        internal int? MaximumPower { get; init; }
        internal int? MaximumManaValue { get; init; }
        internal bool SeparateRemainder { get; init; }
        internal bool RevealedRemainder { get; init; }
        internal bool FromAmong { get; init; }
        internal TopHandReference HandReference { get; init; }

        internal LookDestination Destination { get; init; }
        internal BattlefieldEntry Entry { get; init; }
        internal int? MinimumPower { get; init; }
        internal bool ManaValueUsesX { get; init; }
        internal int? TotalManaValue { get; init; }
        internal bool RemainderIncludesFailedEntries { get; init; }
        internal TopHandSlot HandSlot { get; init; }
        internal CostSpellFilter? HandKind { get; init; }
        internal string? PrefixLabel { get; init; }

        internal bool RestrictsKinds => Kind is not null || Kinds.Count > 0 || MaximumPower is not null || MinimumPower is not null
            || MaximumManaValue is not null || ManaValueUsesX || TotalManaValue is not null;

        internal override BotIntent Intent => BotIntent.CardAdvantage;
        internal override bool ReadsAnnouncedX => Count.XMultiplier is > 0 || Keep?.XMultiplier is > 0 || ManaValueUsesX;
        internal override TriggerOffer EventAmountNeeds => Count.EventAmountOffer | (Keep?.EventAmountOffer ?? default);
        internal override bool HasInstructionValue => true;

        internal override int AttackInstructionValue(in AttackInstructionWorth worth) =>
            Destination == LookDestination.Battlefield && worth.Controller.Zones.Library.Count > 0
                ? worth.ForController(BattlefieldTopSelection.Forecast(this, worth.Controller, Keep?.Printed ?? 1)) : 0;

        internal override int InstructionValue(GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            TopSelection.Gain(game, this, source);

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Count.SourceIn(writer) is not { } count) return null;
            var keep = Keep is null ? "null" : Keep.SourceIn(writer);
            if (keep is null) return null;
            var kind = Kind is null ? null : CardKindPhrase.SourceIn(Kind, writer);
            if (Kind is not null && kind is null) return null;
            var handKind = HandKind is null ? null : CardKindPhrase.SourceIn(HandKind, writer);
            if (HandKind is not null && handKind is null) return null;
            var source = $"new EffectDef.LookAssignments({count}, {keep}, EffectDef.LookRemainder.{Remainder})";
            var wording = Wording == AssignmentWording.Default ? null : "Wording = " + string.Join(" | ",
                Enum.GetValues<AssignmentWording>().Where(value => value != 0 && Wording.HasFlag(value))
                    .Select(value => $"EffectDef.AssignmentWording.{value}"));
            var kinds = Kinds.Count == 0 ? null : Kinds.Select(value => CardKindPhrase.SourceIn(value, writer)).ToArray();
            if (kinds?.Any(value => value is null) == true) return null;
            string?[] attributes = [wording, UpTo ? "UpTo = true" : null, Domain ? "Domain = true" : null,
                Reveal ? "Reveal = true" : null, kind is null ? null : $"Kind = {kind}",
                Take == TopTake.Numbered ? null : $"Take = EffectDef.TopTake.{Take}",
                kinds is null ? null : $"Kinds = Seq.Of<CostSpellFilter>({string.Join(", ", kinds)})",
                MaximumPower is { } power ? $"MaximumPower = {DefinitionLiterals.Number(power)}" : null,
                MaximumManaValue is { } mv ? $"MaximumManaValue = {DefinitionLiterals.Number(mv)}" : null,
                SeparateRemainder ? "SeparateRemainder = true" : null, RevealedRemainder ? "RevealedRemainder = true" : null,
                FromAmong ? "FromAmong = true" : null,
                Destination == default ? null : $"Destination = EffectDef.LookDestination.{Destination}",
                Entry == default ? null : $"Entry = EffectDef.BattlefieldEntry.{Entry}",
                MinimumPower is { } minimum ? $"MinimumPower = {DefinitionLiterals.Number(minimum)}" : null,
                ManaValueUsesX ? "ManaValueUsesX = true" : null,
                TotalManaValue is { } total ? $"TotalManaValue = {DefinitionLiterals.Number(total)}" : null,
                RemainderIncludesFailedEntries ? "RemainderIncludesFailedEntries = true" : null,
                HandSlot == default ? null : $"HandSlot = EffectDef.TopHandSlot.{HandSlot}",
                handKind is null ? null : $"HandKind = {handKind}",
                PrefixLabel is null ? null : $"PrefixLabel = {DefinitionLiterals.Literal(PrefixLabel)}",
                HandReference == default ? null : $"HandReference = EffectDef.TopHandReference.{HandReference}"];
            return attributes.All(value => value is null) ? source
                : source + $" {{ {string.Join(", ", attributes.OfType<string>())} }}";
        }

        /// <summary>The cards that would go to the chosen destination, as far as the library reaches (CR 609.3).</summary>
        internal int CardsKept(LibraryTakeProbe probe, Player player) =>
            ReferenceEquals(player, probe.Controller) ? CardsKept(probe.Context(), player) : 0;

        private int CardsKept(EffectContext context, Player player) => KeepCount(context, CardsSeen(context, player));

        private int KeepCount(EffectContext context, int count) =>
            Take is TopTake.All or TopTake.Any or TopTake.ChosenKind ? count
                : Math.Clamp(Keep?.Evaluate(context) ?? 0, 0, count);

        private int CardsSeen(EffectContext context, Player player) =>
            Math.Clamp(Count.Evaluate(context), 0, player.Zones.Library.Count);

        /// <summary>What leaves the library: the kept cards, and the rest too unless it goes to the bottom. None of it is
        /// drawn, so taking the last card doesn't lose the game by itself (CR 704.5b).</summary>
        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player)
        {
            if (probe.DrawsOnly || !ReferenceEquals(player, probe.Controller)) return 0;
            var context = probe.Context();
            return Remainder is LookRemainder.ChosenBottom or LookRemainder.RandomBottom
                ? Math.Min(player.Zones.Library.Count, CardsKept(context, player) + (HandSlot == TopHandSlot.None ? 0 : 1))
                : CardsSeen(context, player);
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var count = Math.Max(0, Count.Evaluate(context));
            var keep = KeepCount(context, count);
            if (Take != TopTake.Numbered)
            {
                if (count == 0) return;
                var kind = Take == TopTake.ChosenKind ? await ChooseKind(context).ConfigureAwait(false) : Kind;
                if (Take == TopTake.ChosenKind && kind is null) return;
                var slots = Take == TopTake.Slots ? Kinds : default;
                // A remainder with a sentence of its own waits until the taken cards have moved (CR 608.2c).
                _ = await new LibrarySelection(count, kind, Reveal, Remainder, Take == TopTake.RequiredOne ? 1 : 0, keep, OrderAfterTake: SeparateRemainder)
                {
                    TakeAll = Take is TopTake.All or TopTake.ChosenKind,
                    Slots = slots,
                    MaximumPower = MaximumPower,
                    Destination = Destination,
                    Entry = Entry,
                    MinimumPower = MinimumPower,
                    MaximumManaValue = ManaValueUsesX ? new QuantityDef.X().Evaluate(context) : MaximumManaValue,
                    TotalManaValue = TotalManaValue,
                    RemainderIncludesFailedEntries = RemainderIncludesFailedEntries,
                    HandSlot = HandSlot,
                    HandKind = HandKind,
                    RevealChosen = !Reveal && Destination == LookDestination.Hand,
                    PrintedPrompt = LookAssignmentsPhrase.Print(this),
                    SkipEmptyChoice = true,
                }.Resolve(context).ConfigureAwait(false);
                return;
            }
            // "You may reveal ... and put it into your hand. Put the rest ..." is two sentences: the kept card has moved
            // before the rest is ordered (CR 608.2c). One sentence that keeps some and puts the rest elsewhere is one move.
            _ = await new LibrarySelection(count, Kind, Reveal, Remainder, UpTo ? 0 : keep, keep,
                OrderAfterTake: Kind is not null && UpTo).Resolve(context).ConfigureAwait(false);
        }

        private async ValueTask<CostSpellFilter?> ChooseKind(EffectContext context)
        {
            if (Kinds is not { Count: > 0 } kinds) return null;
            var player = context.Controller;
            var resolution = context.Resolution;
            var decision = resolution.DecisionsOf(player);
            if (!player.IsInGame || decision is not null && !decision.IsSeated(player)) return null;
            if (decision is null) return kinds[0];
            var names = kinds.Select(CardKindPhrase.PrintBare).ToArray();
            var view = resolution.Game?.ForLibraryDistribution(new LibraryDistributionPick(false, []) { ChoosesKind = true });
            var question = new ChooseOne<string>(player, resolution.ForObject(new DecisionContext(
                DecisionReason.Declarative, $"Choose {string.Join(" or ", names)}") { View = view }), names)
            {
                RebuildAfterDeparture = request => player.IsInGame && decision.IsSeated(player) ? request : null,
            };
            var answer = await decision.Ask(question, resolution.Ct).ConfigureAwait(false);
            var index = Array.IndexOf(names, answer);
            return index >= 0 && player.IsInGame ? kinds[index] : null;
        }
    }
}
