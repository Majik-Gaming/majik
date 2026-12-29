using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Discover casting routes exercise payment, face choices and restrictions while an ability resolves.")]
[Trait("NotAGuard", "Discover lifecycle games before printed-line proof")]
public sealed partial class DiscoverInAGameTests
{
    private const string Source = "Discover fixture";
    private const string Mouse = "Manifold Mouse";
    private const string Anthem = "Glorious Anthem";

    // CR 118.9d, 601.2f, 702.33 and 702.175. Only payable optional costs
    // appear, and choosing the free way never pays an additional cost.
    [Theory]
    [InlineData(Mouse, "Mountain", 2, true, 2)]
    [InlineData(Mouse, "Mountain", 2, false, 0)]
    [InlineData(Mouse, "Mountain", 1, false, 0)]
    [InlineData("Vines of Vastwood", "Forest", 1, true, 1)]
    [InlineData("Vines of Vastwood", "Forest", 0, false, 0)]
    public async Task ExtraCostsAreOptionalAndOnlyAffordableWaysAreOffered(
        string name, string land, int available, bool pay, int manaSpent)
    {
        var table = Position(name, 2, [.. Enumerable.Repeat(land, available), "Grizzly Bears"]);
        using var game = table.Facade;
        var bear = (Creature)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(bear.InstanceId);
        table.ModeAnswer = pay ? 1 : 0;
        var casts = new List<Spell>();
        game.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell.Card?.Name == name) casts.Add(Assert.IsType<Spell>(e.Spell));
        });
        var maxPower = 0;
        var way = new List<PromptDto>();
        table.Observe = p =>
        {
            maxPower = Math.Max(maxPower, bear.Power);
            if (p.ModeOptions is not null && game.LiveStack.CurrentlyResolving is TriggeredAbility { Source: ICard { Name: Source } })
                way.Add(p);
        };

        await Play(table);

        var affordable = available >= (name == Mouse ? 2 : 1);
        if (affordable)
        {
            var options = Assert.Single(way).ModeOptions!;
            Assert.Equal(2, options.Count);
            Assert.Contains(name == Mouse ? "offspring" : "kicker", options[1].Text, StringComparison.OrdinalIgnoreCase);
        }
        else Assert.Empty(way);
        var cast = Assert.Single(casts);
        Assert.Equal(manaSpent, cast.ManaSpent.Total);
        Assert.Equal(manaSpent, table.Alice.Zones.Battlefield.CardsView.OfType<Land>().Count(l => l.IsTapped));
        if (name == Mouse)
        {
            Assert.Equal(pay, Assert.IsType<Creature>(cast.Card).WasOffspringPaid);
            Assert.Equal(pay ? 1 : 0, table.Alice.Zones.Battlefield.CardsView.OfType<Creature>()
                .Count(c => c.IsToken && c.Name == Mouse && c.Power == 1 && c.Toughness == 1));
        }
        else Assert.Equal(pay ? 6 : 2, maxPower);
    }

    [Theory]
    [InlineData("Shrapnel Blast", "Ornithopter", null, 5, 0)]
    [InlineData("Shrapnel Blast", null, null, 0, 0)]
    [InlineData("Lightning Bolt", "Mountain", "Thalia, Guardian of Thraben", 3, 1)]
    [InlineData("Lightning Bolt", null, "Thalia, Guardian of Thraben", 0, 0)]
    [InlineData("Lightning Bolt", null, "Drannith Magistrate", 0, 0)]
    [InlineData("Naturalize", null, null, 0, 0)]
    public async Task DiscoverHonorsTargetsRestrictionsAndMandatoryCosts(
        string name, string? resource, string? restriction, int damage, int manaSpent)
    {
        var table = Position(name, 2, resource is null ? [] : [resource],
            restriction is null ? [] : [restriction]);
        using var game = table.Facade;
        table.PreferTargets.Add(table.Bob.Id);
        Spell? cast = null;
        Card? hit = null;
        game.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.FromZone == ZoneType.Library && e.ToZone == ZoneType.Exile)
                hit = Assert.IsAssignableFrom<Card>(e.ArrivedCard);
        });
        game.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell.Card?.Name != Source)
            {
                Assert.Null(cast);
                cast = Assert.IsType<Spell>(e.Spell);
            }
        });
        var payment = resource is null ? null : table.In(table.Alice, ZoneType.Battlefield, resource);

        await Play(table);

        Assert.NotNull(hit);
        Assert.Equal(damage == 0 ? ZoneType.Hand : ZoneType.Graveyard, hit.Zone);
        Assert.Equal(20 - damage, table.Bob.LifeTotal);
        Assert.Equal(damage > 0, table.Prompts.Any(p => CastOffer(p, name)));
        if (damage > 0)
        {
            Assert.Same(hit, cast!.Card);
            Assert.Equal(manaSpent, cast.ManaSpent.Total);
        }
        else Assert.Null(cast);
        if (payment?.Name == "Ornithopter") Assert.Equal(ZoneType.Graveyard, payment.Zone);
        if (payment is Land land) Assert.True(land.IsTapped);
    }

    [Theory]
    [InlineData("Bonecrusher Giant", 3, "Stomp", 2)]
    [InlineData("Wear // Tear", 3, "Tear", 1)]
    [InlineData("Bala Ged Recovery", 3, "Bala Ged Recovery", 3)]
    [InlineData("Hangarback Walker", 0, "Hangarback Walker", 0)]
    [InlineData("Skewer the Critics", 3, "Skewer the Critics", 3)]
    public async Task TheRetainedSpellUsesOneLegalFaceAndZeroForX(string name, int bound, string face, int value)
    {
        var skewer = name == "Skewer the Critics";
        var table = Position(name, bound, alice: skewer ? ["Mountain"] : [], bob: [Anthem],
            graveyard: name == "Bala Ged Recovery" ? ["Forest"] : null);
        using var game = table.Facade;
        var anthem = table.In(table.Bob, ZoneType.Battlefield, Anthem);
        table.PreferTargets.AddRange([anthem.InstanceId, table.Bob.Id]);
        table.Observe = p =>
        {
            if (p.ModeOptions?.FirstOrDefault(m => m.Text.Contains(face, StringComparison.Ordinal)) is { } way)
                table.ModeAnswer = way.Index;
        };
        if (skewer) table.StartInHand(table.Alice, game.Game.CreateCard(table.Alice, "Shock"));
        var casts = new List<(string Name, int Value, int Mana, int X)>();
        game.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell.Card?.Name is Source or "Shock") return;
            var spell = Assert.IsType<Spell>(e.Spell);
            casts.Add((spell.Card!.Name, SpellManaValue.Of(spell), spell.ManaSpent.Total, spell.ChosenX ?? 0));
        });

        await Play(table, skewer ? table.In(table.Alice, ZoneType.Hand, "Shock") : null);

        Assert.Equal((face, value, 0, 0), Assert.Single(casts));
        var labels = table.Prompts.SelectMany(p => p.ModeOptions ?? []).Select(m => m.Text).ToArray();
        Assert.DoesNotContain(labels, s => s.Contains("Fuse", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(labels, s => s.Contains("Bala Ged Sanctuary", StringComparison.Ordinal));
        Assert.DoesNotContain(labels, s => s.Contains("Spectacle", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(table.Prompts, p => p.ExpectedKinds.Contains(nameof(ChooseXCommand)));
    }

    private static LiveTable Position(string hit, int amount, string[]? alice = null, string[]? bob = null,
        bool withMisses = false, string[]? graveyard = null)
    {
        var library = withMisses
            ? new[] { "Forest", "Mountain", "Plains", "Island", "Swamp", "Wastes", "Forest", "Mountain",
                "Plains", "Island", "Swamp", "Wastes", "Forest", "Mountain", "Plains", "Island", hit, hit, hit }
            : Enumerable.Repeat(hit, 12).ToArray();
        var table = LiveTable.Create(new Seat(Battlefield: alice, Graveyard: graveyard, Library: library, Wastes: 0),
            new Seat(Battlefield: bob), new Seat());
        table.KeepOpeningHands = true;
        table.StartInHand(table.Alice, DefinitionBuild.Build(Fixture(amount), table.Alice));
        return table;
    }

    private static CardDefinition Fixture(int amount) => CardDefinition.Creature(Source, "{0}", 1, 1)
        .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"),
            new EffectDef.Discover(new QuantityDef.Fixed(amount)))).Build();

    private static bool CastOffer(PromptDto p, string name) =>
        p.YesNoView?.Question == $"Cast {name} without paying its mana cost?";

    private static async Task Play(LiveTable table, ICard? first = null)
    {
        var source = table.In(table.Alice, ZoneType.Hand, Source);
        await table.RunAsync(first is null
            ? table.InMain(() => LiveTable.Cast(source))
            : table.InMain(() => LiveTable.Cast(first), () => LiveTable.Cast(source)));
        table.Problems.Should().BeEmpty();
    }
}
