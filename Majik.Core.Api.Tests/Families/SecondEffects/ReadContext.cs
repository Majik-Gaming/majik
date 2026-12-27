using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

// What a reader file is given: the node the walk is on, with the path, role, time and root definition the switch in
// SecondEffectReads has for it.
internal struct ReadContext(List<ReadSlot> slots, LineSlot location, string reader, bool playable, object node,
    object definition, string role, ReadTime time, ObjectFilter? expression, ReadContext.Walk walk)
{
    internal delegate void Walk(object node, string path, string role, ReadTime time, ObjectFilter? expression = null);

    private static readonly CharacteristicSet[] Characteristics = Enum.GetValues<CharacteristicSet>()
        .Where(flag => flag is not (CharacteristicSet.None or CharacteristicSet.All)).ToArray();

    internal string Reader => reader;
    internal string RecordName => node.GetType().Name;
    internal object Definition => definition;
    internal string Role { get; set; } = role;
    internal ReadTime Time { get; set; } = time;

    internal void Add(string role, string property, ReadTime time) =>
        slots.Add(new(location, new(reader, role, property, time), (object?)expression ?? node, playable));

    internal void Exclude(string reason) =>
        slots.Add(new(location, new(reader, Role + "/" + RecordName, "none", Time), node, playable, reason));

    internal void Uncovered(string role) =>
        slots.Add(new(location, new(reader, role, "uncovered", ReadTime.Unknown), null, playable));

    internal void Visit(object child, string property, string role, ReadTime time) =>
        walk(child, location.Path + "." + property, role, time);

    internal void EnterCost()
    {
        Role = "resource/" + RecordName;
        Time = ReadTime.Pay;
    }

    internal bool AddChosenFace()
    {
        if (!Role.StartsWith("spell/", StringComparison.Ordinal)) return false;
        Add(Role + "/" + RecordName, "chosen face", Time);
        return true;
    }

    internal ReadFlow AddCharacteristics(ObjectFilter filter)
    {
        if (filter.Reads == CharacteristicSet.None) return ReadFlow.Children;
        var leaf = Role + "/" + RecordName;
        if ((filter.Reads & ~CharacteristicSet.Controller) != CharacteristicSet.None) Add(leaf, "copy", Time);
        foreach (var characteristic in Characteristics)
            if ((filter.Reads & characteristic) != 0) Add(leaf, characteristic.ToString(), Time);
        return ReadFlow.Children;
    }
}
