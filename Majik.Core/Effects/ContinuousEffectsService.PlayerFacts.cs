using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    // Once a player total is read, writers of that total can invalidate just the effects that observe it.
    internal GrantMutation PlayerFactReads { get; private set; }

    private void NotePlayerFactReaders(ContinuousEffect effect)
    {
        if (effect is IDefinedEffect definition)
            PlayerFactReads |= StaticPlayerPolicy.Reads(definition.Def.Affects);
    }

    internal void PlayerFactsChanged(GrantMutation changed)
    {
        if ((PlayerFactReads & changed) != 0) BumpGeneration(changed);
    }

    private (long Generation, bool Any) _shieldCounters = (-1, false);

    // CR 122.1c. A combat search asks this for every line. Counters, zone changes and phasing all advance the generation.
    internal bool AnyShieldCounter(Game.Game game)
    {
        if (_shieldCounters.Generation == _generation) return _shieldCounters.Any;
        var any = false;
        foreach (var player in game.Players)
        {
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count && !any; i++) any = ShieldCounter.Protects(cards[i]);
        }
        _shieldCounters = (_generation, any);
        return any;
    }

    private sealed class PlayerGuardMemo
    {
        internal long Generation;
        internal readonly Dictionary<(ObjectFilter Filter, Player? You), bool> Answers = [];
    }

    private PlayerGuardMemo? _playerGuards;
    // Count work from projected and live reads even though their answers are isolated.
    internal int PlayerGuardEvaluations { get; private set; }

    internal bool ReadPlayerGuard(ObjectFilter filter, in LiveScope scope, Permanent source)
    {
        var memo = _playerGuards ??= new();
        if (memo.Generation != _generation)
        {
            memo.Generation = _generation;
            memo.Answers.Clear();
        }
        var key = (filter, scope.You);
        if (!memo.Answers.TryGetValue(key, out var answer))
        {
            memo.Answers.Add(key, answer = LiveDefinition.Matches(filter, scope, source));
            PlayerGuardEvaluations++;
        }
        return answer;
    }
}
