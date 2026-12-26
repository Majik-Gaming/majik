using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal struct ReadContext(
    SecondEffectReads.ReadWalker walker, object node, LineSlot location, string role, ReadTime time, ObjectFilter? expression)
{
    private static readonly CharacteristicSet[] Characteristics = Enum.GetValues<CharacteristicSet>()
        .Where(flag => flag is not (CharacteristicSet.None or CharacteristicSet.All)).ToArray();

    internal string Reader => walker.Reader;
    internal string RecordName => node.GetType().Name;
    internal List<ReadSlot> Slots => walker.Slots;
    internal string Role { get; set; } = role;
    internal ReadTime Time { get; set; } = time;

    // When set, this replaces traversal for the named child and returns true.
    internal Func<string, object, ReadContext, bool>? ReadChild { get; set; }

    internal void Add(string role, string property, ReadTime time) =>
        Slots.Add(new(location, new(Reader, role, property, time), (object?)expression ?? node, walker.Playable));

    internal void Exclude(string reason) =>
        Slots.Add(new(location, new(Reader, Role + "/" + RecordName, "none", Time), node, walker.Playable, reason));

    internal void Uncovered(string role) =>
        Slots.Add(SecondEffectReads.Unknown(location, Reader, role, walker.Playable));

    internal void Visit(object child, string property, string role, ReadTime time) =>
        walker.Visit(child, location.Path + "." + property, role, time);

    internal void ExcludeOffBattlefield() =>
        Exclude("CR 109.2, 400.1 (off the battlefield, with no characteristic read)");

    internal void ExcludePlayerOnly() =>
        Exclude("CR 109.2, 608.2h (a count of players, life or cards in hand)");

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

    internal static bool ReadsCharacteristics(ObjectFilter filter) =>
        (filter.Reads & ~CharacteristicSet.Controller) != CharacteristicSet.None;

    internal ReadFlow AddCharacteristics(ObjectFilter filter)
    {
        if (filter.Reads == CharacteristicSet.None) return ReadFlow.Children;
        var leaf = Role + "/" + RecordName;
        if (ReadsCharacteristics(filter)) Add(leaf, "copy", Time);
        foreach (var characteristic in Characteristics)
            if ((filter.Reads & characteristic) != 0) Add(leaf, characteristic.ToString(), Time);
        return ReadFlow.Children;
    }
}
