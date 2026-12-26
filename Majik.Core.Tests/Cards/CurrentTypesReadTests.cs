using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Cards;

/// <summary>
/// #4467 — <see cref="CurrentCharacteristics.HasType"/> / <see cref="CurrentCharacteristics.HasSubtype"/>,
/// the reads BannedSymbols.txt names in place of <c>card.HasType</c>.
/// </summary>
public sealed class CurrentTypesReadTests
{
    private readonly TestGame _game = new();

    [Fact]
    public void PermanentOnBattlefield_AnswersFromTheLayers()
    {
        var alice = _game.Alice;
        var effects = _game.Services.Effects;
        var land = _game.Place(alice, new Land("Mutavault") { Owner = alice, Controller = alice, ActiveEffects = effects });

        CurrentCharacteristics.HasType(land, CardType.Creature).Should().BeFalse();

        TypeEffects.RegisterLandAnimation(effects, land, CardSubtype.Elemental, 2, 2, grantsHaste: false);

        CurrentCharacteristics.HasType(land, CardType.Creature).Should().BeTrue("CR 613.1d");
        CurrentCharacteristics.HasType(land, CardType.Land).Should().BeTrue();
        CurrentCharacteristics.HasSubtype(land, CardSubtype.Elemental).Should().BeTrue();
    }

    [Fact]
    public void CardOffTheBattlefield_AnswersFromTheCard()
    {
        var alice = _game.Alice;
        var bears = _game.Place(alice, new Creature("Grizzly Bears", "1G", 2, 2, subtypes: new[] { CardSubtype.Bear })
        {
            Owner = alice,
        }, ZoneType.Graveyard);

        CurrentCharacteristics.HasType(bears, CardType.Creature).Should().BeTrue();
        CurrentCharacteristics.HasType(bears, CardType.Land).Should().BeFalse();
        CurrentCharacteristics.HasSubtype(bears, CardSubtype.Bear).Should().BeTrue();
    }
}
