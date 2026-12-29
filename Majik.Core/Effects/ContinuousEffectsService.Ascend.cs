using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    private bool _possibleAscend;
    private bool _mayGrantAscend;
    private bool _restoringAscend;

    internal bool NeedsAscendMarker => !_possibleAscend;
    internal void NotePossibleAscend() => _possibleAscend = true;

    private void NoteAscendEffect(ContinuousEffect effect)
    {
        if (_mayGrantAscend || !AscendRules.CanGive(effect)) return;
        _mayGrantAscend = true;
        NotePossibleAscend();
    }

    internal void RestoreAscendBoard() => _restoringAscend = true;

    internal void FinishRestoringAscendBoard(ContinuousEffectsService? source)
    {
        if (source is not null)
        {
            _possibleAscend |= source._possibleAscend;
            _mayGrantAscend |= source._mayGrantAscend;
        }
        _restoringAscend = false;
    }

    // CR 702.131b. The state change happens after one settled instruction, before
    // its triggers are announced or state-based actions can remove a permanent.
    private bool SettleAscend()
    {
        if (SeatedGame is not { } game || _observing || _restoringAscend) return false;
        var players = game.Players;
        var gained = 0;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (player.HasLost || player.HasCitysBlessing || player.Zones.Battlefield.Count < AscendRules.Threshold)
                continue;
            var permanents = player.Zones.Battlefield.CardsView;
            for (var j = 0; j < permanents.Count; j++)
            {
                if (permanents[j] is not Permanent { IsPresentOnBattlefield: true } candidate
                    || !ReferenceEquals(candidate.Controller, player)
                    || (!_mayGrantAscend && !candidate.HasRawAscendMarker)
                    || !candidate.HasEffectiveKeyword(AscendRules.Keyword)) continue;
                gained |= 1 << i;
                break;
            }
        }
        if (gained == 0) return false;

        // Every seat that qualifies sees the same board. Publish after all
        // latches and the continuous characteristics are current.
        for (var i = 0; i < players.Count; i++)
            if ((gained & (1 << i)) != 0) players[i].GainCitysBlessing();
        BumpGeneration(GrantMutation.Blessing);
        for (var i = 0; i < players.Count; i++)
            if ((gained & (1 << i)) != 0) players[i].PublishCitysBlessing();
        return true;
    }
}
