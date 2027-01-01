using System;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>All legal picks in one target slot (CR 608.2b), optionally joined to the source.
    /// Distributive records the printed "each" for rendering. The source remains a non-target.</summary>
    public sealed record Target(int Slot, bool Distributive = false, ThisObject? JoinedSource = null) : Affected
    {
        /// <summary>A printed fact: several targets changed with no "each" ("up to two target creatures gain flying").
        /// Every pick is still affected, as <see cref="Distributive"/> says: without that, resolution refuses it.</summary>
        public bool NoEach { get; init; }

        internal override bool ReadsEntryHistory(IReadOnlyList<Targeting.TargetSpec> targets) =>
            (uint)Slot < (uint)targets.Count && targets[Slot].Filter is Targeting.ZoneSelector { Filter.ReadsEntryHistory: true };

        internal override string? AskedAbout(IReadOnlyList<Targeting.TargetSpec> targets) =>
            targets is [var target] ? target.Description : null;

        internal override int? TargetSlot => Slot;

        internal override Affected AtTargetSlot(int slot) => this with { Slot = slot };

        internal override bool OnlyWhileACreature => false;

        internal override string? DeclarationWords(IRenderer renderer) =>
            renderer.Target(Slot) is { Filter: Targeting.DefendingPlayerPermanentSelector } defending
                ? defending.Description : base.DeclarationWords(renderer);

        internal override (Card? Card, ObjectRef? Object) NamedObject(EffectContext context) =>
            context.Target(Slot) is Permanent { IsPresentOnBattlefield: true } permanent
                ? (permanent, permanent.Ref) : default;

        internal override string DelayedWords(IRenderer renderer, string? earlierWord) =>
            earlierWord ?? CardText.Families.RemovalPhrase.Write(this, renderer).Text;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            JoinedSource is null
            ? $"new Affected.Target({DefinitionLiterals.Number(Slot)}{(Distributive ? ", Distributive: true" : "")})"
                + (NoEach ? " { NoEach = true }" : "") : null;

        internal override IEnumerable<Permanent> Foreseen(Abilities.ActivatedAbility activation, Game.GameContext game) =>
            Game.Activating.ActivationTargetPreview.Single(activation, game, game.Self.Game?.Services.Effects)
                ?.LegalCandidates.OfType<Permanent>() ?? [];

        internal override IReadOnlyList<object> Resolve(EffectContext context)
        {
            if (NoEach && !Distributive) throw new NotSupportedException("Only several targets go without \"each\" (CR 601.2c).");
            var picks = context.Targets(Slot);
            if (!Distributive && picks.Count > 1) picks = [picks[0]];
            if (JoinedSource?.Resolve(context) is not [var source] || picks.Contains(source)) return picks;
            return [source, .. picks];
        }
    }
}
