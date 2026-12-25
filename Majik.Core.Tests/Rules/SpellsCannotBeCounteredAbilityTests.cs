using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

/// <summary>CR 101.2, 604.1, 611.3a: "[type] spells [you control] can't be countered" is asked of the permanents on
/// the battlefield as something would counter the spell. Each case counters the spell and sees what happened.</summary>
public sealed class SpellsCannotBeCounteredAbilityTests : IDisposable
{
    private readonly TestGame _game = new();

    public void Dispose() => _game.Dispose();

    [Theory]
    // source zone, "you control", covered type, caster is the source's controller, spell is a creature, countered
    [InlineData(ZoneType.Battlefield, true, CardType.Creature, true, true, false)]
    [InlineData(ZoneType.Battlefield, true, CardType.Creature, true, false, true)]
    [InlineData(ZoneType.Battlefield, true, CardType.Creature, false, true, true)]
    [InlineData(ZoneType.Battlefield, false, CardType.Creature, false, true, false)]
    [InlineData(ZoneType.Battlefield, true, null, true, false, false)]
    [InlineData(ZoneType.Hand, true, CardType.Creature, true, true, true)]
    public void TheSpellIsCounteredExactlyWhenNoAbilityCoversIt(
        ZoneType sourceZone, bool yoursOnly, CardType? covered, bool own, bool creature, bool countered)
    {
        var source = new Enchantment("Source", "{1}{G}");
        source.SetOwner(_game.Alice);
        source.SetController(_game.Alice);
        source.AddAbility(new SpellsCannotBeCounteredAbility(source,
            new SpellsCannotBeCounteredDef(covered is { } type ? new CostSpellFilter.Type(type) : new CostSpellFilter.Any(), yoursOnly)));
        _game.Place(_game.Alice, source, sourceZone);
        var caster = own ? _game.Alice : _game.Bob;
        Card card = creature ? new Creature("Grizzly Bears", "{1}{G}", 2, 2) : new Instant("Lightning Bolt", "{R}");
        var spell = _game.PushSpell(caster, _game.Place(caster, card, ZoneType.Hand));

        OracleSpellBinder.CounterSpell(_game.Services.Stack, spell).Should().Be(countered);

        _game.Services.Stack.GetAll().Contains(spell).Should().Be(!countered);
    }
}
