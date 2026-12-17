
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Services;

namespace Majik.Core.Effects;

/// <summary>CR 702.98a, 614.1c — one optional addition to a permanent's entry event.</summary>
internal sealed class UnleashReplacement(Permanent card, string name, object key)
    : IReplacementEffect<ZoneMoveIntent>, IReplacementSource
{
    internal const string Keyword = "Unleash";

    internal static bool IsKeyword(string name) => string.Equals(name, Keyword, StringComparison.OrdinalIgnoreCase);

    internal static bool IsMarker(KeywordAbility marker) => marker.Arg is null && IsKeyword(marker.Keyword);

    // The copy path supplies copiable values through the entry projection.
    internal static bool Grants(ContinuousEffect effect) =>
        effect is IDefinedEffect defined and not DefinedEffect { Copy: not null }
        && defined.Def.Parts.Any(p => p is LayerPart.Abilities { Change: AbilityChange.AddAbilities add }
            && add.Added.Any(a => a is AbilityDef.Keyword { Value: null } k && IsKeyword(k.Name)));

    ICard? IReplacementSource.Source => card;
    string IReplacementSource.SourceName => $"{Keyword} ({name})";
    public object Tag => key;
    public bool OneShot => false;
    public bool RequiresChoice => true;
    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) => true;
    public ZoneMoveIntent Preview(ZoneMoveIntent intent, IReadOnlyList<object> history) => intent;
    public ZoneMoveIntent IfNotAsked(ZoneMoveIntent intent, IReadOnlyList<object> history) => intent;

    public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
    {
        if (EntryCounters.EnteringController(intent, card) is { } controller)
            ZoneServiceRegistry.Get(controller)?.ReportChoiceSkipped(card, this);
        return intent;
    }

    public async ValueTask<ZoneMoveIntent?> ReplaceAsync(
        ZoneMoveIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
    {
        if (EntryCounters.EnteringController(intent, card) is not { HasLost: false } controller
            || ctx.DecisionsOf(controller) is not { } decisions)
            return intent;

        var question = new DecisionContext(DecisionReason.AsEnters,
            $"Unleash: Have {name} enter with an additional +1/+1 counter?")
        {
            View = ctx.Game,
            SourceName = name,
            HiddenWithEntrant = true,
        };
        var accepted = await EntryBatch.Ask(decisions, new YesNo(controller, question), key, ctx.Ct).ConfigureAwait(false);
        ctx.Ct.ThrowIfCancellationRequested();
        return accepted
            ? intent with { PlusOneCountersOnEnter = checked(intent.PlusOneCountersOnEnter + 1) }
            : intent;
    }

    // Rule 614.5. Declining also uses the instance's one opportunity for this move.
    private readonly record struct Occurrence(ObjectRef Entrant, Timestamp Since, bool Granted, int Ordinal);

    internal static bool MayApply(ZoneMoveIntent move, Permanent card) =>
        !card.HasLeftTheGame && (card.HasUnleashMarker
            || EntryCounters.EnteringController(move, card)?.Game?.Services.Effects is { } effects
            && (effects.HasRegisteredUnleashGrant
                || effects.HasRegisteredCopyEffect && CopyGifts.Latest(effects, card, asEntering: true) is not null));

    internal sealed class Entry
    {
        private ZoneMoveIntent? _move;
        private long _generation;
        private bool _readsCounters;
        private List<UnleashReplacement>? _instances;
        private int _index;
        private int _historyCount = -1;

        internal int Remaining => (_instances?.Count ?? 0) - _index;

        private UnleashReplacement? Current => Remaining > 0 ? _instances![_index] : null;

        internal UnleashReplacement? Next(ZoneMoveIntent move, Permanent card, IReadOnlyList<object> history,
            ReplacementBus bus, ref bool readEntrant, ref ObjectCharacteristics? entrant)
        {
            if (EntryCounters.EnteringController(move, card) is not { HasLost: false, Game: { } game }) return null;
            var effects = game.Services.Effects;
            var sameLayers = _generation == effects.Generation;
            if (sameLayers && ReferenceEquals(_move, move) && _historyCount == history.Count) return Current;

            if (sameLayers && (!_readsCounters || ReferenceEquals(_move, move))
                && _historyCount + 1 == history.Count && Current is { } previous && Equals(previous.Tag, history[^1]))
            {
                _index++;
            }
            else
            {
                _generation = effects.Generation;
                _index = 0;
                _instances?.Clear();
                if (!readEntrant)
                {
                    entrant = LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Abilities, bus);
                    readEntrant = true;
                }
                _readsCounters = entrant is not null && effects.EntryAbilitiesReadCounters();
                Read(move, card, entrant, history);
            }

            _move = move;
            _historyCount = history.Count;
            return Current;
        }

        private void Read(ZoneMoveIntent move, Permanent card, ObjectCharacteristics? entrant, IReadOnlyList<object> history)
        {
            HashSet<object>? used = history.Count == 0 ? null : new(history);
            var name = entrant?.Name ?? move.EntryFace?.Name ?? card.Name;

            if (entrant is null)
            {
                var ordinal = 0;
                foreach (var ability in card.AbilitiesOnEntryFace(move.EnteringFaceOrdinal))
                    if (ability is KeywordAbility marker && IsMarker(marker) && !marker.FromCountedGrant)
                        Add(new(card.Ref, default, false, ordinal++));
                return;
            }

            Dictionary<(Timestamp, bool), int>? ordinals = null;
            foreach (var ability in entrant.Abilities)
            {
                if (ability.Def is not AbilityDef.Keyword { Value: null } keyword || !IsKeyword(keyword.Name)) continue;
                var origin = (ability.Since, ability.IsGranted);
                var ordinal = (ordinals ??= []).GetValueOrDefault(origin);
                ordinals[origin] = ordinal + 1;
                Add(new(card.Ref, ability.Since, ability.IsGranted, ordinal));
            }

            void Add(Occurrence occurrence)
            {
                if (used?.Contains(occurrence) != true) (_instances ??= []).Add(new(card, name, occurrence));
            }
        }
    }
}
