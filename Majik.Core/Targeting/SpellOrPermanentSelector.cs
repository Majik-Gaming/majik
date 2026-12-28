using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.Targeting;

/// <summary>One target slot can name an object from either zone (CR 115.1, 601.2c).</summary>
internal sealed record SpellOrPermanentSelector : Selector
{
    private readonly SpellSelector _spells;
    private readonly ZoneSelector _permanents;

    internal SpellOrPermanentSelector(ObjectFilter spell, ObjectFilter permanent)
    {
        _spells = new SpellSelector(spell);
        _permanents = new ZoneSelector(ZoneType.Battlefield, permanent);
    }

    internal ObjectFilter Spell => _spells.Filter;
    internal ObjectFilter Permanent => _permanents.Filter;

    public override IReadOnlyList<object> Select(SelectorView view) =>
        [.. TargetEvaluator.SelectFrom(_spells, view), .. TargetEvaluator.SelectFrom(_permanents, view)];

    internal bool Matches(object candidate, TargetChooser chooser) =>
        candidate is Permanent { IsPresentOnBattlefield: true, HasLeftTheGame: false } permanent
            ? LiveDefinition.Matches(Permanent, new LiveScope(chooser.Source as Permanent, chooser.Controller,
                chooser.Controller.Game?.Services.Effects) { TargetSource = chooser.SourceObject }, permanent)
            : _spells.Matches(candidate, chooser.Controller, chooser.X);
}
