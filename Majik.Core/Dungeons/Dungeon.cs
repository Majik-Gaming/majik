using Majik.Core.Abilities;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Dungeons;

/// <summary>
/// A dungeon card in its owner's command zone with their venture marker on it (CR 309.2, 309.3).
/// It is not a permanent and is never cast (CR 309.2a). Its owner controls it and its room
/// abilities, whose source it is.
/// </summary>
internal sealed class Dungeon
{
    private readonly TriggeredAbility[] _roomAbilities;

    internal Dungeon(DungeonDefinition definition, Player owner)
    {
        Id = DeterministicIdScope.NewId();
        Definition = definition;
        Owner = owner;
        _roomAbilities = Enumerable.Range(0, definition.Rooms.Count).Select(index => RoomAbility(index)).ToArray();
    }

    public Guid Id { get; }
    public DungeonDefinition Definition { get; }
    public Player Owner { get; }

    /// <summary>The room the venture marker is on (CR 309.4a).</summary>
    public int Room { get; private set; }

    public bool OnBottommostRoom => Definition.Rooms[Room].LeadsTo.Count == 0;

    /// <summary>One room ability per room, in the rooms' order.</summary>
    public IReadOnlyList<TriggeredAbility> RoomAbilities => _roomAbilities;

    internal void MoveTo(int room) => Room = room;

    // CR 309.4c — "When you move your venture marker into this room, [effect]."
    internal TriggeredAbility RoomAbility(int index, TriggerIdentity? restored = null)
    {
        var room = Definition.Rooms[index];
        return new(restored, this, Owner, new RoomEntered(index), [new Effect(room.Text, room.Resolve)],
            targetRequests: room.Targets)
        {
            Program = TriggerProgram.OfRule(RuleTrigger.DungeonRoom, index, room.Targets?.Count ?? 0),
        };
    }

    private sealed record RoomEntered(int Index) : ITriggerCondition
    {
        public Type EventType => typeof(VentureMarkerMovedEvent);

        public bool Matches(GameEvent e, ITriggeredAbility ability) =>
            e is VentureMarkerMovedEvent moved && ReferenceEquals(moved.Dungeon, ability.Source) && moved.Room == Index;
    }
}
