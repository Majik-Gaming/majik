using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>CR 702.54, 614.1c — one static ability's addition to the entry event.</summary>
internal sealed class BloodthirstReplacement(Permanent card, int amount, object key)
    : IReplacementEffect<ZoneMoveIntent>, IReplacementSource
{
    internal const string Keyword = "Bloodthirst";

    internal static bool IsKeyword(string name) => string.Equals(name, Keyword, StringComparison.OrdinalIgnoreCase);

    internal static bool IsMarker(KeywordAbility marker) =>
        IsKeyword(marker.Keyword) && (marker.Arg is >= 0 || marker.Arg is null && marker.Parameter == "X");

    internal static KeywordAbility Marker(ICard card, Player controller, int? value,
        bool fromCardData = false, bool granted = false)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        return new KeywordAbility(Keyword, card, controller, value)
        {
            Parameter = value?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "X",
            FromCardData = fromCardData,
            FromCountedGrant = granted,
        };
    }

    internal static bool Grants(ContinuousEffect effect) => effect is { Layer: Layer.Abilities } and IDefinedEffect defined
        && defined.Def.Parts.Any(p => p is LayerPart.Abilities { Change: AbilityChange.AddAbilities add }
            && add.Added.Any(a => a is AbilityDef.Keyword k && IsKeyword(k.Name)));

    ICard? IReplacementSource.Source => card;
    public object Tag => key;
    public bool OneShot => false;
    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) => true;
    public ZoneMoveIntent Replace(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        intent with { PlusOneCountersOnEnter = checked(intent.PlusOneCountersOnEnter + amount) };

    // CR 614.5, 702.54c. A stamp distinguishes each layer 1 or 6 effect.
    // Separate occurrences from the same effect retain their order.
    private readonly record struct Occurrence(ObjectRef Entrant, Timestamp Since, bool Granted, int Ordinal);

    internal static bool MayApply(ZoneMoveIntent move, Permanent card) =>
        !card.HasLeftTheGame && (card.HasBloodthirstMarker || LegacyBoard.EntryStaticsGrantKeyword(move, card, Keyword)
            || EntryCounters.EnteringController(move, card)?.Game?.Services.Effects is { } effects
            && (effects.HasRegisteredBloodthirstGrant || CopyGifts.Latest(effects, card, asEntering: true) is not null));

    /// <summary>One move's ordered offers, shared by successive commuting applications.</summary>
    internal sealed class Entry
    {
        private ZoneMoveIntent? _move;
        private Player? _controller;
        private long _damageVersion = -1;
        private long _generation;
        private int _damage;
        private List<BloodthirstReplacement>? _instances;
        private int _index;
        private int _historyCount = -1;
        private bool _counterSensitive;

        internal int Remaining => (_instances?.Count ?? 0) - _index;

        internal BloodthirstReplacement? Next(ZoneMoveIntent move, Permanent card, IReadOnlyList<object> history,
            ReplacementBus bus, ref bool readEntrant, ref ObjectCharacteristics? entrant)
        {
            if (EntryCounters.EnteringController(move, card) is not { HasLost: false, Game: { } game } controller)
                return null;
            var turn = game.Services.TurnState;
            var effects = game.Services.Effects;
            var newDamage = !ReferenceEquals(_controller, controller) || _damageVersion != turn.DamageVersion;
            if (newDamage)
            {
                _controller = controller;
                _damageVersion = turn.DamageVersion;
                _damage = turn.DamageDealtToOpponents(controller);
            }
            var sameView = !newDamage && _generation == effects.Generation;
            if (sameView && ReferenceEquals(move, _move) && _historyCount == history.Count)
                return Current;

            if (sameView && !_counterSensitive && _historyCount + 1 == history.Count
                && history.Count > 0 && Current is { } previous && Equals(previous.Tag, history[^1]))
            {
                _index++;
            }
            else
            {
                _generation = effects.Generation;
                _instances = null;
                _index = 0;
                if (_damage > 0)
                {
                    if (!readEntrant)
                    {
                        entrant = LegacyBoard.EntryCharacteristics(move, CharacteristicSet.Abilities, bus);
                        readEntrant = true;
                    }
                    _counterSensitive = entrant is not null && LegacyBoard.EntryAbilitiesReadCounters(move, card, effects);
                    Read(move, card, history, entrant);
                }
            }

            _move = move;
            _historyCount = history.Count;
            return Current;
        }

        private BloodthirstReplacement? Current =>
            _instances is { } instances && _index < instances.Count ? instances[_index] : null;

        private void Read(ZoneMoveIntent move, Permanent card, IReadOnlyList<object> history,
            ObjectCharacteristics? entrant)
        {
            HashSet<object>? used = history.Count == 0 ? null : new(history);
            if (entrant is null)
            {
                var ordinal = 0;
                foreach (var ability in card.AbilitiesOnEntryFace(move.EnteringFaceOrdinal))
                    if (ability is KeywordAbility marker && IsMarker(marker) && !marker.FromCountedGrant)
                        Add(marker.Arg, new(card.Ref, default, false, ordinal++));
                return;
            }

            var ordinals = new Dictionary<(Timestamp, bool), int>();
            foreach (var ability in entrant.Abilities)
            {
                if (ability.Def is not AbilityDef.Keyword keyword || !IsKeyword(keyword.Name)) continue;
                var origin = (ability.Since, ability.IsGranted);
                var ordinal = ordinals.GetValueOrDefault(origin);
                ordinals[origin] = ordinal + 1;
                Add(keyword.Value, new(card.Ref, origin.Since, origin.IsGranted, ordinal));
            }

            void Add(int? value, Occurrence occurrence)
            {
                var count = value ?? _damage;
                if (count <= 0 || used?.Contains(occurrence) == true) return;
                (_instances ??= []).Add(new(card, count, occurrence));
            }
        }
    }
}
