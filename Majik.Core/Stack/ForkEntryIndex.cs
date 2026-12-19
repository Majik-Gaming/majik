using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;

namespace Majik.Core.Stack;

/// <summary>CR 400.7, 603.3: the selected entry for an operand, or its reason for being absent.
/// Two entries of one object can only be mapped using their separate entry IDs.</summary>
internal sealed class ForkEntryIndex(int capacity)
{
    private readonly Dictionary<Guid, (IStackObject Original, IStackObject? Copy)> _byEntry = new(capacity);
    private readonly Dictionary<IStackObject, (Guid First, bool Repeated)> _byObject = new(capacity, ReferenceEqualityComparer.Instance);
    private Dictionary<Spell, Spell?>? _departed;
    private HashSet<StackEntry>? _omittedWithSameId;
    private Dictionary<ObjectRef, (Spell Original, Spell? Copy)>? _powerSpells;

    internal void Add(Guid id, IStackObject original, IStackObject? copy)
    {
        if (!_byEntry.TryAdd(id, (original, copy)) && !ReferenceEquals(_byEntry[id].Original, original))
            (_omittedWithSameId ??= []).Add(new StackEntry(original, id));
        if (!_byObject.TryAdd(original, (id, false)))
        {
            var previous = _byObject[original];
            if (previous.First != id) _byObject[original] = (previous.First, true);
        }
    }

    // A spell object itself is copied once even when the stack lists it twice.
    // Its entries still have separate IDs and a bare target of both is ambiguous.
    internal Spell? ExistingSpell(Spell original) =>
        _byObject.TryGetValue(original, out var info) ? _byEntry[info.First].Copy as Spell : null;

    internal void Reject(Guid id)
    {
        var entry = _byEntry[id];
        _byEntry[id] = (entry.Original, null);
    }

    internal IStackObject? Find(IStackObject operand, out bool present)
    {
        if (operand is StackEntry exact)
        {
            present = _byEntry.TryGetValue(exact.EntryId, out var entry)
                && ReferenceEquals(entry.Original, exact.Object);
            if (present) return entry.Copy is { } mapped ? new StackEntry(mapped, exact.EntryId) : null;
            present = _omittedWithSameId?.Contains(exact) == true;
            return null;
        }

        present = _byObject.TryGetValue(operand, out var info);
        if (!present || info.Repeated) return null;
        var first = _byEntry[info.First];
        return ReferenceEquals(first.Original, operand) ? first.Copy : null;
    }

    /// <summary>CR 608.2h, 707.10. A live reader needs the cast spell's own entry in the copy.</summary>
    internal bool HasCastPowerSpell(TriggeringObject named, Player caster, TriggeringObject mapped, Player? mappedCaster)
    {
        if (_powerSpells is null)
        {
            _powerSpells = new();
            foreach (var (original, entry) in _byObject)
                if (original is Spell { IsCopy: false, SourceObject: { } source } spell)
                {
                    var copy = entry.Repeated ? null : _byEntry[entry.First].Copy as Spell;
                    if (!_powerSpells.TryAdd(source, (spell, copy))) _powerSpells[source] = (spell, null);
                }
        }
        return _powerSpells.TryGetValue(named.Object, out var entries)
            && ReferenceEquals(entries.Original.Card, named.Card) && ReferenceEquals(entries.Original.Controller, caster)
            && entries.Copy is { IsCopy: false, SourceObject: { } copiedRef } copyOfSpell && copiedRef == mapped.Object
            && ReferenceEquals(copyOfSpell.Card, mapped.Card) && ReferenceEquals(copyOfSpell.Controller, mappedCaster)
            && mapped.HasStayedIn(ZoneType.Stack);
    }

    internal bool TryGetDeparted(Spell spell, out Spell? copy)
    {
        copy = null;
        return _departed?.TryGetValue(spell, out copy) == true;
    }

    internal void RememberDeparted(Spell spell, Spell? copy) =>
        (_departed ??= new(ReferenceEqualityComparer.Instance)).Add(spell, copy);
}
