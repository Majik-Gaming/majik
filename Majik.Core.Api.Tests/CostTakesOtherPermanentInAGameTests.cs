using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>The client is told when paying an ability's cost takes a permanent other than its
/// source (CR 602.1a, 605.3a, 701.21a): one click must not spend another creature.</summary>
[OwnCardRows("what the snapshot says about each card's cost, which playing its lines does not show")]
public sealed class CostTakesOtherPermanentInAGameTests
{
    [Theory]
    // tap another: station (CR 702.184a), crew (CR 702.122a), saddle (CR 702.171a)
    [InlineData("Galvanizing Sawship", "Activated", true)]
    [InlineData("Smuggler's Copter", "Activated", true)]
    [InlineData("Quilled Charger", "Activated", true)]
    [InlineData("Springleaf Drum", "Mana", true)]
    [InlineData("Heritage Druid", "Mana", true)]
    // sacrifice a permanent of a kind, also when the source can be the one
    [InlineData("Viscera Seer", "Activated", true)]
    [InlineData("Phyrexian Altar", "Mana", true)]
    // only itself, mana, life
    [InlineData("Mind Stone", "Activated", false)]
    [InlineData("Mind Stone", "Mana", false)]
    [InlineData("Lotus Petal", "Mana", false)]
    [InlineData("Forest", "Mana", false)]
    [InlineData("Tendo Ice Bridge", "Mana", false)]
    [InlineData("Bloodstained Mire", "Activated", false)]
    public async Task TheSnapshotSaysWhetherPayingTakesAnotherPermanent(string name, string kind, bool takesAnother)
    {
        var t = LiveTable.Create(new Seat(Battlefield: [name, "Grizzly Bears"]), new Seat());

        var abilities = await Abilities(t, name, t.Alice.Zones.Battlefield);

        var ofKind = abilities.Where(a => IsKind(a, kind)).ToList();
        ofKind.Should().NotBeEmpty();
        ofKind.Any(a => a.SpendsOtherPermanents).Should().Be(takesAnother);
    }

    [Fact]
    public async Task ACopysSacrificeThisCostTakesOnlyTheCopy()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Clone", "Wastes", "Wastes", "Wastes", "Wastes"],
            Battlefield: ["Mind Stone", "Sakura-Tribe Elder", "Island", "Island", "Island", "Island"]), new Seat());
        var elder = t.In(t.Alice, ZoneType.Battlefield, "Sakura-Tribe Elder");
        t.PreferTargets.Add(elder.InstanceId);
        var clone = t.In(t.Alice, ZoneType.Hand, "Clone");
        GameStateDto? state = null;
        var cast = false;

        await t.RunAsync(p =>
        {
            if (!(t.AliceTurn && t.IsMain)) return null;
            if (!cast) { cast = true; return LiveTable.Cast((Card)clone); }
            if (t.StackCount == 0) state ??= t.Facade.GetStateFor(t.Alice.Id);
            return null;
        });

        t.Problems.Should().BeEmpty();
        var battlefield = state!.Players[0].Battlefield.Cards;
        var copy = battlefield.SingleOrDefault(c => c.InstanceId == clone.InstanceId);
        copy.Should().NotBeNull(string.Join(", ", battlefield.Select(c => c.Name)));
        var copied = copy!.Abilities.Where(a => a.Kind == "Activated").ToList();
        copied.Should().NotBeEmpty();
        copied.Should().OnlyContain(a => !a.SpendsOtherPermanents);
    }

    [Theory]
    // A lent ability answers for the permanent that has it (CR 113.7, 201.5a).
    [InlineData("Viscera Seer", true)]
    [InlineData("Sakura-Tribe Elder", false)]
    public async Task ALentAbilitySaysItForTheBearer(string lender, bool takesAnother)
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Agatha's Soul Cauldron", "Badgermole Cub"], Graveyard: [lender]), new Seat());
        var cauldron = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Agatha's Soul Cauldron");
        var cub = t.In(t.Alice, ZoneType.Battlefield, "Badgermole Cub");
        var card = t.In(t.Alice, ZoneType.Graveyard, lender);
        GameStateDto? state = null;
        var exiled = false;

        await t.RunAsync(p =>
        {
            if (!(t.AliceTurn && t.IsMain) || t.StackCount > 0) return null;
            if (!exiled)
            {
                exiled = true;
                t.TargetOrder.Enqueue(card.InstanceId);
                t.TargetOrder.Enqueue(cub.InstanceId);
                var exile = cauldron.Abilities.OfType<ActivatedAbility>().First(a => a.GrantedFrom is null);
                return new ActivateAbilityCommand(cauldron.InstanceId, exile.Id);
            }
            state ??= t.Facade.GetStateFor(t.Alice.Id);
            return null;
        });

        t.Problems.Should().BeEmpty();
        var lent = state!.Players[0].Battlefield.Cards.Single(c => c.InstanceId == cub.InstanceId)
            .Abilities.Where(a => a.GrantedFromCardName == lender).ToList();
        lent.Should().ContainSingle();
        lent[0].SpendsOtherPermanents.Should().Be(takesAnother);
    }

    private static ActivatedAbilityDef Draw(CostDef cost) =>
        new(Seq.Of(cost), default, new EffectDef.Draw(new QuantityDef.Fixed(1)), TimingDef.AnyTime);

    // CR 721.2a: an ability under a station symbol is there only with the counters.
    // CR 613.1f, 113.7: an ability a static ability gives has its bearer as its source.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAbilityOnlyTheBattlefieldGivesSaysItToo(bool takesAnother)
    {
        CostDef cost = takesAnother ? new CostDef.Sacrifice(ObjectFilter.Is(CardType.Land), 1, "a land") : new CostDef.SacrificeSelf();
        var t = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Forest"]), new Seat());
        Permanent Ship(string name) => (Permanent)DefinitionBuild.Build(CardDefinition.Artifact(name, "{2}")
            .WithStationSymbol(2, null, Draw(cost)).Build(), t.Alice);
        var ship = Ship("Threshold Fixture");
        var giver = (Permanent)DefinitionBuild.Build(CardDefinition.Artifact("Giver Fixture", "{2}")
            .WithAbility(new StaticActivatedAbilityGrant(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl, Draw(cost)))
            .Build(), t.Alice);
        t.PlaceBuilt(t.Alice, ship);
        t.PlaceBuilt(t.Alice, Ship("Uncharged Fixture"));
        t.PlaceBuilt(t.Alice, giver);
        ship.Counters.Add(CounterType.Charge, 2);
        GameStateDto? state = null;
        await t.RunAsync(_ => { if (t.AliceTurn && t.IsMain) state ??= t.Facade.GetStateFor(t.Alice.Id); return null; });

        t.Problems.Should().BeEmpty();
        var cards = state!.Players[0].Battlefield.Cards;
        cards.Single(c => c.Name == "Uncharged Fixture").Abilities.Should().NotContain(a => a.Kind == "Activated");
        foreach (var name in new[] { "Threshold Fixture", "Grizzly Bears" })
            cards.Single(c => c.Name == name).Abilities.Where(a => a.Kind == "Activated").Should().ContainSingle(name)
                .Which.SpendsOtherPermanents.Should().Be(takesAnother, name);
    }

    [Theory]
    [InlineData("Ninja of the Deep Hours", "Hand", true)]
    [InlineData("Fallaji Excavation", "Hand", false)]
    [InlineData("Krosan Tusker", "Hand", false)]
    public async Task AbilitiesOfCardsInOtherZonesSayItToo(string name, string zone, bool takesAnother)
    {
        var t = LiveTable.Create(new Seat(Hand: [name]), new Seat());

        var abilities = await Abilities(t, name, t.Alice.Zones.Hand);

        abilities.Where(a => a.Kind == "Activated").Any(a => a.SpendsOtherPermanents).Should().Be(takesAnother, zone);
    }

    private static bool IsKind(AbilityDto a, string kind) =>
        kind == "Mana" ? a.Kind.EndsWith("ManaAbility", StringComparison.Ordinal) : a.Kind == kind;

    private static async Task<IReadOnlyList<AbilityDto>> Abilities(LiveTable t, string name, IZone zone)
    {
        var card = zone.GetCards().First(c => c.Name == name);
        GameStateDto? state = null;
        await t.RunAsync(_ => { if (t.AliceTurn && t.IsMain) state ??= t.Facade.GetStateFor(t.Alice.Id); return null; });
        t.Problems.Should().BeEmpty();
        var me = state!.Players[0];
        return me.Battlefield.Cards.Concat(me.Hand.Cards).Single(c => c.InstanceId == card.InstanceId).Abilities;
    }
}
