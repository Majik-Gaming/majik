using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "plays fixed game scenarios and uses the family registry only to build two fixture abilities")]
public sealed class CountedBonusInteractionTests
{
    // CR 613.1d, 613.4c, 704.5f, 704.5m. A land changes type while the Aura stays in place.
    [Fact]
    public void ASecondSwampKillsTheEnchantedCreature()
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Swamp");
        var host = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var aura = Enchant(game, game.Alice, "Quag Sickness", host);
        Assert.Equal(1, host.GetEffectiveToughness());

        game.Services.Effects.Register(TypeEffects.SetLandTypes(land, Selector.Source, [CardSubtype.Swamp]));
        game.CheckStateBasedActions();

        Assert.Equal(ZoneType.Graveyard, host.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    // Each group counts the other group in layer 7c, including a member of both. CR 613.1d, 613.4c.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSamePassSeesAnArtifactCreatureInBothGroups(bool reverse)
    {
        using var game = new TestGame();
        var host = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var other = (Creature)game.Place(game.Alice, "Hill Giant");
        game.Place(game.Alice, "Sol Ring");
        var family = StaticCountBonusInAGameTests.Family;
        string[] lines =
        [
            "of:creatures_you_control +1/+0; artifact you control",
            "of:artifact_creatures_you_control +0/+1; creature you control",
        ];
        foreach (var parameters in reverse ? lines.Reverse() : lines)
        {
            using var scope = game.Game.EnterScope();
            var definition = CardDefinition.Enchantment("Fixture Anthem", "{2}");
            foreach (var ability in family.Define(new LineReading(family.Name, parameters))!)
                definition.WithAbility(ability);
            game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        }
        Assert.Equal((3, 2), (host.GetEffectivePower(), host.GetEffectiveToughness()));
        game.Services.Effects.Register(TypeEffects.AddType(host, CardType.Artifact));
        Assert.Equal((4, 4), (host.GetEffectivePower(), host.GetEffectiveToughness()));
        Assert.Equal((5, 3), (other.GetEffectivePower(), other.GetEffectiveToughness()));

        // The +2/+0 is applied after setting base P/T and before switching it (CR 613.4b–d).
        game.Services.Effects.Register(PtEffects.BecomesPt(other, 3, 7));
        game.Services.Effects.Register(PtEffects.SwitchPt(other));
        Assert.Equal((7, 5), (other.GetEffectivePower(), other.GetEffectiveToughness()));
    }

    // CR 109.5, 301.5d, 303.4e. Only control of the source changes which player counts.
    [Theory]
    [InlineData("Blanchwood Armor", true)]
    [InlineData("Manaforce Mace", false)]
    public void OnlyChangingControlOfTheSourceChangesWhoseLandsCount(string name, bool aura)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Forest");
        game.Place(game.Bob, "Mountain");
        var host = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var source = aura ? Enchant(game, game.Alice, name, host) : (Permanent)game.Place(game.Alice, name);
        if (!aura) source.AttachTo(host);
        Assert.Equal(4, host.GetEffectivePower());
        host.ChangeController(game.Bob);
        Assert.Equal(4, host.GetEffectivePower());
        source.ChangeController(game.Bob);
        Assert.Equal(aura ? 2 : 3, host.GetEffectivePower());

        // CR 704.5m–n. When the host stops being a creature, the Equipment stays and the Aura goes.
        game.Services.Effects.Register(TypeEffects.AddType(host, CardType.Artifact));
        game.Services.Effects.Register(TypeEffects.NotACreature(host));
        game.CheckStateBasedActions();
        Assert.Null(source.AttachedTo);
        Assert.Equal(aura ? ZoneType.Graveyard : ZoneType.Battlefield, source.Zone);
    }

    // CR 800.4a. The host and the counted permanents stay.
    [Fact]
    public async Task AnAuraLeavesWithItsOwnerAndStopsCountingOtherEnchantments()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var host = (Creature)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Glorious Anthem");
        Enchant(game, game.Carol, "Ancestral Mask", host);
        Assert.Equal(4, host.GetEffectivePower());
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 2);
        Assert.True(game.Carol.HasLost);
        Assert.Equal(2, host.GetEffectivePower());
    }

    private static Permanent Enchant(TestGame game, Player player, string name, Creature host)
    {
        var source = (Permanent)game.Place(player, name, ZoneType.Hand);
        game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, player, auraEntry: AuraEntry.AttachedTo(host));
        return source;
    }
}
