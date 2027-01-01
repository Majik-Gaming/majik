namespace Majik.Core.Game;

public sealed partial class TurnState
{
    // CR 705.3. Some replacements need to know whether this is a player's first batch.
    private HashSet<Guid>? _playersWhoFlipped;

    internal bool HasFlipped(Guid player) => _playersWhoFlipped?.Contains(player) == true;

    internal bool RecordCoinFlip(Guid player) => (_playersWhoFlipped ??= []).Add(player);
}
