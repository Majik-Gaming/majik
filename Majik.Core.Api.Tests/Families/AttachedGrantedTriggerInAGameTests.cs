using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A quoted triggered ability an Aura or Equipment gives the creature it is attached to (CR 301.5, 303.4, 611.3a, 613.1f),
/// played with the printed cards: the creature has the ability, so its controller controls the trigger (CR 113.8, 603.3a), and
/// a trigger that exists is no longer the attachment's (CR 113.7a).
/// </summary>
public sealed class AttachedGrantedTriggerInAGameTests
{
    private static Permanent Find(LiveTable table, Player player, string name) =>
        (Permanent)table.In(player, ZoneType.Battlefield, name);

    private static List<(Permanent Source, Player Controller)> Firings(LiveTable table)
    {
        var firings = new List<(Permanent, Player)>();
        table.Facade.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability.Source is Permanent source) firings.Add((source, e.Ability.Controller));
        });
        return firings;
    }

    private static int Triggers(Permanent permanent) => permanent.Abilities.OfType<ITriggeredAbility>().Count();

    private static int Named(Player player, string token) =>
        player.Zones.Battlefield.GetCards().Count(c => c is Permanent { IsToken: true } && c.Name.Contains(token, StringComparison.Ordinal));

    // CR 613.7: a static ability's effect has its source's timestamp.
    private static DefinedStaticEffect LoseAll(Selector affected, Permanent source) =>
        new(ContinuousEffectDef.Of(affected, new LayerPart.Abilities(AbilityChange.RemoveAll)), Layer.Abilities, source);

    private static readonly Selector Memnites = Selector.Permanents(ObjectFilter.Is(CardSubtype.Construct));

    // CR 109.5, 303.4: Alice's Aura on an opponent's creature. That player is asked, and draws.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheControllerOfTheEnchantedCreatureControlsTheTriggerAndDraws(int players)
    {
        var (alice, bob) = (new Seat(Battlefield: ["Sixth Sense"]), new Seat(Battlefield: ["Memnite"]));
        var table = players == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
        using var facade = table.Facade;
        var bearer = Find(table, table.Bob, "Memnite");
        Find(table, table.Alice, "Sixth Sense").AttachTo(bearer);
        table.BobAttacks.Add((bearer.InstanceId, () => table.Alice.Id));
        var firings = Firings(table);
        var draws = new List<Player>();
        facade.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (facade.CurrentPhase == StepStateType.CombatDamage) draws.Add(e.Player);
        });

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Equal([(bearer, table.Bob)], firings);
        Assert.Equal([table.Bob], draws);
    }

    // CR 301.5c, 611.3a: only the creature the Equipment is on has the trigger.
    [Fact]
    public async Task AnEquipmentThatMovedBeforeTheAttackServesOnlyItsNewCreature()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Diamond Pick-Axe", "Memnite", "Ornithopter"]), new Seat());
        using var facade = table.Facade;
        var (first, second) = (Find(table, table.Alice, "Memnite"), Find(table, table.Alice, "Ornithopter"));
        var axe = Find(table, table.Alice, "Diamond Pick-Axe");
        axe.AttachTo(first);
        table.Attack.AddRange([first.InstanceId, second.InstanceId]);
        var firings = Firings(table);

        await table.RunAsync(table.InStep(StepStateType.BeginningOfCombat, () =>
        {
            axe.AttachTo(second);
            return null;
        }), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal([(second, table.Alice)], firings);
        Assert.Equal((0, 1), (Triggers(first), Triggers(second)));
        Assert.Equal(1, Named(table.Alice, "Treasure"));
    }

    // CR 113.7a, 113.8: whatever happens to the attachment or the host, the trigger on the stack resolves for the player it
    // triggered for.
    [Theory]
    [InlineData("moves")]
    [InlineData("leaves")]
    [InlineData("loses-its-abilities")]
    [InlineData("host-loses-its-abilities")]
    [InlineData("host-is-stolen")]
    public async Task ATriggerOnTheStackResolvesForThePlayerItTriggeredFor(string response)
    {
        var table = LiveTable.Create(
            new Seat(Battlefield: ["Diamond Pick-Axe", "Memnite", "Ornithopter", "Darksteel Ingot"]), new Seat());
        using var facade = table.Facade;
        var (host, other) = (Find(table, table.Alice, "Memnite"), Find(table, table.Alice, "Ornithopter"));
        var axe = Find(table, table.Alice, "Diamond Pick-Axe");
        axe.AttachTo(host);
        table.Attack.Add(host.InstanceId);
        var firings = Firings(table);
        var answered = false;

        await table.RunAsync(p =>
        {
            if (!answered && firings.Count > 0 && table.StackCount > 0)
            {
                answered = true;
                var effects = facade.Game.Services.Effects;
                var ingot = Find(table, table.Alice, "Darksteel Ingot");
                if (response == "moves") axe.AttachTo(other);
                else if (response == "leaves") facade.Zones.MoveCardTo(axe, ZoneType.Graveyard);
                else if (response == "loses-its-abilities")
                    effects.Register(LoseAll(Selector.Permanents(ObjectFilter.Is(CardSubtype.Equipment)), ingot));
                else if (response == "host-loses-its-abilities") effects.Register(LoseAll(Memnites, ingot));
                else effects.Register(ControlEffects.Gain(host, table.Bob));
            }
            return null;
        }, maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.True(answered);
        Assert.Equal([(host, table.Alice)], firings);
        Assert.Equal((1, 0), (Named(table.Alice, "Treasure"), Named(table.Bob, "Treasure")));
    }

    // CR 613.7: on the host, the later of the loss and the grant wins. Equipping gives the Equipment a new timestamp
    // (CR 613.7e). On the granter, the grant depends on the loss and never applies (CR 613.8a).
    [Theory]
    [InlineData("host-after-the-grant", 0)]
    [InlineData("host-before-the-grant", 1)]
    [InlineData("granter-after-the-grant", 0)]
    [InlineData("granter-before-the-grant", 0)]
    public async Task LosingAllAbilitiesFollowsTheTimestampOnTheHostAndEndsTheGrantOnTheGranter(string lost, int expected)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Darksteel Ingot", "Diamond Pick-Axe", "Memnite"]), new Seat());
        using var facade = table.Facade;
        var host = Find(table, table.Alice, "Memnite");
        var axe = Find(table, table.Alice, "Diamond Pick-Axe");
        var affected = lost.StartsWith("host", StringComparison.Ordinal)
            ? Memnites : Selector.Permanents(ObjectFilter.Is(CardSubtype.Equipment));
        var before = lost.EndsWith("before-the-grant", StringComparison.Ordinal);
        table.Attack.Add(host.InstanceId);
        var firings = Firings(table);

        await table.RunAsync(table.InStep(StepStateType.BeginningOfCombat, () =>
        {
            if (before)
                facade.Game.Services.Effects.Register(LoseAll(affected, Find(table, table.Alice, "Darksteel Ingot")));
            axe.AttachTo(host);
            if (!before)
            {
                // CR 613.7a: a source that enters now gives the loss the later timestamp.
                var silencer = (Permanent)DefinitionBuild.Build(CardDefinition.Artifact("Fixture Silencer", "{1}").Build(), table.Alice);
                table.PlaceBuilt(table.Alice, silencer);
                facade.Game.Services.Effects.Register(LoseAll(affected, silencer));
            }
            return null;
        }), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(expected, firings.Count);
    }

    // CR 113.2c, 613.4c: two copies give the change twice and two triggers.
    [Fact]
    public async Task TwoCopiesOnOneCreatureGiveTwoTriggersAndTheChangeTwice()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Curious Inquiry", "Curious Inquiry", "Memnite"]), new Seat());
        using var facade = table.Facade;
        var host = Find(table, table.Alice, "Memnite");
        foreach (var aura in table.Alice.Zones.Battlefield.GetCards().Where(c => c.Name == "Curious Inquiry").Cast<Permanent>().ToList())
            aura.AttachTo(host);
        table.Attack.Add(host.InstanceId);
        var firings = Firings(table);
        (int, int) stats = default;

        await table.RunAsync(table.InStep(StepStateType.BeginningOfCombat, () =>
        {
            stats = StaticBonusProof.Stats(host);
            return null;
        }), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal((3, 3), stats);
        Assert.Equal([(host, table.Alice), (host, table.Alice)], firings);
        Assert.Equal(2, Named(table.Alice, "Clue"));
    }

    // CR 603.10a: the creature looks back to what it had as it died, so the trigger happens though the Aura goes with it.
    [Fact]
    public Task ADiesTriggerHappensThoughTheAuraGoesWithItsHost() => Scarring("host", 1);

    [Theory]
    [InlineData("together", 1)]
    [InlineData("aura", 0)]
    [InlineData("aura-first", 0)]
    public Task ADiesTriggerNeedsTheGrantAsTheHostDies(string what, int expected) => Scarring(what, expected);

    private static async Task Scarring(string what, int expected)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Infernal Scarring"]), new Seat(Battlefield: ["Memnite"]));
        using var facade = table.Facade;
        var host = Find(table, table.Bob, "Memnite");
        var aura = Find(table, table.Alice, "Infernal Scarring");
        aura.AttachTo(host);
        var firings = Firings(table);

        await table.RunAsync(table.InMain(() =>
        {
            if (what == "host") facade.Zones.MoveCardTo(host, ZoneType.Graveyard);
            else if (what == "together")
                facade.Zones.MoveCardsTo([new(host, ZoneType.Graveyard), new(aura, ZoneType.Graveyard)]);
            else
            {
                facade.Zones.MoveCardTo(aura, ZoneType.Graveyard);
                if (what == "aura-first") facade.Zones.MoveCardTo(host, ZoneType.Graveyard);
            }
            return null;
        }), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal(Enumerable.Repeat((host, table.Bob), expected), firings);
    }

    // CR 301.5c, 704.5n: a permanent that stops being a creature cannot be equipped.
    [Fact]
    public async Task AHostThatStopsBeingACreatureLosesTheEquipmentAndTheTrigger()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Diamond Pick-Axe", "Darksteel Ingot"]), new Seat());
        using var facade = table.Facade;
        var ingot = Find(table, table.Alice, "Darksteel Ingot");
        var axe = Find(table, table.Alice, "Diamond Pick-Axe");
        var animation = new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Artifact) & ObjectFilter.Other),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])), new LayerPart.PtSet(PtFormula.Of(1, 1))),
            Layer.Type, axe);
        var had = new List<int>();

        await table.RunAsync(table.InMain(() =>
        {
            facade.Game.Services.Effects.Register(animation);
            axe.AttachTo(ingot);
            had.Add(Triggers(ingot));
            facade.Game.Services.Effects.Unregister(animation);
            return null;
        }, () =>
        {
            had.Add(Triggers(ingot));
            return null;
        }), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal([1, 0], had);
        Assert.Null(axe.AttachedTo);
    }

    // CR 111.4, 707.2: a token is a creature like any other to the grant, and a copy of the host takes no granted ability.
    [Fact]
    public async Task ATokenHostHasTheTriggerAndACopyOfTheHostDoesNot()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Diamond Pick-Axe", "Memnite"]), new Seat());
        using var facade = table.Facade;
        var host = Find(table, table.Alice, "Memnite");
        var axe = Find(table, table.Alice, "Diamond Pick-Axe");
        axe.AttachTo(host);
        var had = new List<(int, int)>();
        Permanent? token = null;

        await table.RunAsync(table.InMain(() =>
        {
            token = TokenFactory.CreateCopies(host, table.Alice, 1, facade.Zones).Single();
            had.Add((Triggers(host), Triggers(token)));
            axe.AttachTo(token);
            had.Add((Triggers(host), Triggers(token)));
            return null;
        }), maxTurns: 1);

        Assert.Empty(table.Problems);
        Assert.Equal([(1, 0), (0, 1)], had);
    }

    // CR 603.6, 503.1a: "each upkeep" is every player's, and the token is the bearer's controller's.
    [Fact]
    public async Task AnEachUpkeepTriggerServesTheBearersControllerAtFourSeats()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Verdant Embrace"]), new Seat(), new Seat(Battlefield: ["Memnite"]),
            new Seat());
        using var facade = table.Facade;
        var host = Find(table, table.Carol, "Memnite");
        Find(table, table.Alice, "Verdant Embrace").AttachTo(host);
        var firings = Firings(table);

        await table.RunAsync(_ => null, maxTurns: 4);

        Assert.Empty(table.Problems);
        Assert.True(firings.Count >= 3);
        Assert.All(firings, f => Assert.Equal((host, table.Carol), f));
        Assert.Equal(firings.Count, Named(table.Carol, "Saproling"));
        Assert.All(facade.Seats.Where(s => s != table.Carol), s => Assert.Equal(0, Named(s, "Saproling")));
    }
}
