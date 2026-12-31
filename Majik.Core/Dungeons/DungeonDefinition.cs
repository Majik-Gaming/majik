using Majik.Core.Abilities;
using Majik.Core.Players.Agents;

namespace Majik.Core.Dungeons;

/// <summary>
/// A dungeon card as data (CR 309.1, 309.4): its rooms, listed downwards. Room 0 is the topmost
/// room, the room with no exits is the bottommost, and an exit names a room later in the list
/// (CR 309.5).
/// </summary>
/// <param name="Name">The card's name.</param>
/// <param name="IsUndercity">Only "venture into Undercity" puts it into the game, and nothing else
/// does (CR 701.49d).</param>
/// <param name="Rooms">The rooms, the topmost first.</param>
internal sealed record DungeonDefinition(string Name, bool IsUndercity, IReadOnlyList<DungeonRoomDefinition> Rooms)
{
    public IReadOnlyList<DungeonRoomDefinition> Rooms { get; } = Checked(Name, Rooms);

    private static IReadOnlyList<DungeonRoomDefinition> Checked(string name, IReadOnlyList<DungeonRoomDefinition> rooms)
    {
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentException Refused(string fault) => new($"Dungeon {name}: {fault}.", nameof(rooms));
        var reached = new HashSet<int> { 0 };
        var bottommost = 0;
        for (var i = 0; i < rooms.Count; i++)
        {
            var exits = rooms[i].LeadsTo;
            if (!reached.Contains(i)) throw Refused($"room {rooms[i].Name} cannot be reached");
            if (exits.Count == 0) bottommost++;
            foreach (var exit in exits)
            {
                if (exit <= i || exit >= rooms.Count) throw Refused($"room {rooms[i].Name} does not lead down to a room");
                reached.Add(exit);
            }
        }

        if (bottommost != 1) throw Refused("there must be exactly one bottommost room");
        if (rooms.Select(r => r.Name).Distinct(StringComparer.Ordinal).Count() != rooms.Count)
            throw Refused("two rooms have one name");
        return rooms.ToArray();
    }
}

/// <summary>One room of a dungeon and its room ability (CR 309.4c).</summary>
/// <param name="Name">The room's name, unique in its dungeon.</param>
/// <param name="Text">The room ability's effect, as printed.</param>
/// <param name="LeadsTo">The rooms its arrows point to, by index, in printed order.</param>
/// <param name="Targets">The targets of the room ability, chosen as it goes on the stack.</param>
/// <param name="Resolve">The room ability's effect. It is shared by every copy of a game, so it
/// reads only the resolution context.</param>
internal sealed record DungeonRoomDefinition(
    string Name,
    string Text,
    IReadOnlyList<int> LeadsTo,
    IReadOnlyList<TargetRequest> Targets,
    Func<ResolutionContext, ValueTask> Resolve)
{
    internal DungeonReward Reward { get; init; }
    internal int RewardValue { get; init; }
}

internal enum DungeonReward { Immediate, Library, Draw, Life, SymmetricLoss, Sacrifice }
