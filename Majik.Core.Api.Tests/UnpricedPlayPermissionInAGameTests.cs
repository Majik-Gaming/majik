using Majik.Core.Api.Tests.WholeCards;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[OwnCardRows("which printed price or face a play permission offers, which playing each card's lines does not show")]
public sealed partial class UnpricedPlayPermissionInAGameTests
{
    private const string Dragon = SecondEffectAuditTests.Dragon;
    private const string Impulse = "Reckless Impulse";

    // CR 118.9, 601.2b, 702.137a — choose the printed cost from the client's offer
    // in the same position, with the same card either in hand or under the permission.
    [Theory]
    [SecondEffectCase]
    [InlineData(Dragon, SecondEffectAuditTests.Fireblast, "FromExile", "{0}", ZoneType.Exile, 4, 2)]
    [InlineData(Impulse, "Fireblast", "FromExile", "{0}", ZoneType.Exile, 4, 2)]
    [InlineData(Dragon, "Skewer the Critics", "Spectacle", "{R}", ZoneType.Hand, 3, 0)]
    [InlineData(Dragon, "Skewer the Critics", "FromExile", "{R}", ZoneType.Exile, 3, 0)]
    [InlineData(Impulse, "Skewer the Critics", "FromExile", "{R}", ZoneType.Exile, 3, 0)]
    public async Task ThePrintedPriceIsOfferedAndPaid(
        string source, string name, string kind, string mana, ZoneType from, int damage, int mountains)
    {
        if (source == Dragon && name == SecondEffectAuditTests.Fireblast)
        {
            // The audit game includes the hand control and the one-Mountain near miss.
            await SecondEffectAuditTests.Run(SecondEffect.AlternatePriceUnderPlayPermission);
            return;
        }

        var table = Position(source, name);
        using var facade = table.Facade;
        await table.RunAsync(table.InMain(
            () =>
            {
                table.PreferTargets.Add(table.Bob.Id);
                return LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Lightning Bolt"));
            },
            () => Grant(table, source),
            () =>
            {
                table.PreferTargets.Clear();
                table.PreferTargets.Add(table.Bob.Id);
                var card = table.In(table.Alice, from, name);
                var option = table.Prompts.Last().LegalActions!.CastOptions!
                    .Single(o => o.CardInstanceId == card.InstanceId && o.Kind == kind && o.ManaCost == mana);
                option.Zone.Should().Be(from.ToString());
                if (from == ZoneType.Exile) option.Label.Should().Contain("from exile");
                return new CastSpellCommand(card.InstanceId, [], null, null, option.Id);
            }));

        table.Problems.Should().BeEmpty();
        table.Bob.LifeTotal.Should().Be(17 - damage);
        table.Alice.Zones.Graveyard.GetCards().Count(c => c.Name == "Mountain").Should().Be(mountains);
    }

    // CR 712.9, 116.2a, 305.2a — selecting the back land face spends the land play.
    [Theory]
    [InlineData(Dragon, "Akoum Warrior", "Akoum Teeth", ZoneType.Hand)]
    [InlineData(Dragon, "Akoum Warrior", "Akoum Teeth", ZoneType.Exile)]
    [InlineData(Impulse, "Akoum Warrior", "Akoum Teeth", ZoneType.Exile)]
    [InlineData(Impulse, "Boggart Trawler", "Boggart Bog", ZoneType.Exile)]
    public async Task APlayPermissionOffersTheBackLandFace(string source, string front, string back, ZoneType from)
    {
        var table = Position(source, front);
        using var facade = table.Facade;
        await table.RunAsync(table.InMain(
            () => Grant(table, source),
            () =>
            {
                var card = table.In(table.Alice, from, front);
                var option = table.Prompts.Last().LegalActions!.CastOptions!
                    .Single(o => o.CardInstanceId == card.InstanceId && o.Kind == "BackFace");
                return new CastSpellCommand(card.InstanceId, [], null, null, option.Id);
            },
            () =>
            {
                table.Prompts.Last().LegalActions!.PlayableLandIds.Should().BeEmpty();
                return new PassPriorityCommand();
            }));

        table.Problems.Should().BeEmpty();
        table.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == back);
    }

    // CR 601.3 — direct proposals and the offer go through the same judge.
    [Theory]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Exile)]
    public async Task TheJudgeAcceptsSnuffOutForLife(ZoneType from)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Swamp");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var exile = (Card)game.Place(game.Alice, "Snuff Out", ZoneType.Library);
        game.Place(game.Alice, "Wastes", ZoneType.Library);
        var hand = (Card)game.Place(game.Alice, "Snuff Out", ZoneType.Hand);
        var impulse = game.Place(game.Alice, Impulse, ZoneType.Hand);
        game.AddMana(game.Alice, "1R");
        (await game.CastAsync(game.Alice, impulse)).Should().BeTrue();
        await game.ResolveAsync();
        exile.Zone.Should().Be(ZoneType.Exile);

        var card = from == ZoneType.Hand ? hand : exile;
        game.Script(game.Alice).QueueTargets([bear]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: PrintedCastCosts.Alternative(card)!))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(16);
        bear.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static LiveTable Position(string source, string card)
    {
        var spell = source == Dragon ? "Murder" : source;
        return LiveTable.Create(new Seat(
            Hand: [spell, "Lightning Bolt", card, "Forest"],
            Battlefield: [Dragon, "Swamp", "Swamp", "Swamp", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain"],
            Library: [card, "Wastes"], Wastes: 0), new Seat());
    }

    private static GameCommand Grant(LiveTable table, string source)
    {
        table.PreferTargets.Clear();
        if (source == Dragon)
        {
            table.ModeAnswer = 0;
            table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, Dragon).InstanceId);
        }
        return LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, source == Dragon ? "Murder" : source));
    }
}
