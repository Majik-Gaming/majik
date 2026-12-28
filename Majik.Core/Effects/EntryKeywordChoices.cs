using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Services;

namespace Majik.Core.Effects;

/// <summary>CR 614.5, 614.12. Offer each occurrence of an optional entry keyword once, using the
/// entrant's own face, prospective copy and continuous grants.</summary>
internal sealed class EntryKeywordChoices<T>(string keyword, Func<Permanent, string, object, T> build)
    where T : class, IReplacementEffect<ZoneMoveIntent>
{
    private readonly record struct Occurrence(ObjectRef Entrant, Timestamp Since, bool Granted, int Ordinal);

    internal static bool Grants(ContinuousEffect effect, string name) =>
        effect is IDefinedEffect defined and not DefinedEffect { Copy: not null }
        && defined.Def.Parts.Any(p => p is LayerPart.Abilities { Change: AbilityChange.AddAbilities add }
            && add.Added.Any(a => a is AbilityDef.Keyword { Value: null } k
                && string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase)));

    private ZoneMoveIntent? _move;
    private long _generation;
    private bool _readsCounters;
    private List<T>? _instances;
    private int _index;
    private int _historyCount = -1;

    internal int Remaining => (_instances?.Count ?? 0) - _index;

    private T? Current => Remaining > 0 ? _instances![_index] : null;

    internal T? Next(ZoneMoveIntent move, Permanent card, IReadOnlyList<object> history,
        ReplacementBus bus, ref bool readEntrant, ref ObjectCharacteristics? entrant)
    {
        if (EntryCounters.EnteringController(move, card) is not { HasLost: false, Game: { } game }) return null;
        var effects = game.Services.Effects;
        var sameLayers = _generation == effects.Generation;
        if (sameLayers && ReferenceEquals(_move, move) && _historyCount == history.Count) return Current;

        if (sameLayers && (!_readsCounters || ReferenceEquals(_move, move))
            && _move?.KeywordsOnEntry == move.KeywordsOnEntry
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
            _readsCounters = entrant is not null && LegacyBoard.EntryAbilitiesReadCounters(move, card, effects);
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
                if (ability is KeywordAbility { Arg: null, FromCountedGrant: false } marker && IsKeyword(marker.Keyword))
                    Add(new(card.Ref, default, false, ordinal++));
            return;
        }

        Dictionary<(Timestamp, bool), int>? ordinals = null;
        foreach (var ability in entrant.Abilities)
        {
            if (ability.Def is not AbilityDef.Keyword { Value: null } marker || !IsKeyword(marker.Name)) continue;
            var origin = (ability.Since, ability.IsGranted);
            var ordinal = (ordinals ??= []).GetValueOrDefault(origin);
            ordinals[origin] = ordinal + 1;
            Add(new(card.Ref, ability.Since, ability.IsGranted, ordinal));
        }

        void Add(Occurrence occurrence)
        {
            if (used?.Contains(occurrence) != true) (_instances ??= []).Add(build(card, name, occurrence));
        }
    }

    private bool IsKeyword(string name) => string.Equals(name, keyword, StringComparison.OrdinalIgnoreCase);
}
