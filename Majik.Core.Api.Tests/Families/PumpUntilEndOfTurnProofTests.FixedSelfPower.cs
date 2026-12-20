using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PumpUntilEndOfTurnProofTests
{
    [Theory]
    [InlineData("This Dragon", "\"", "\"", 0, 0)]
    [InlineData("This Dragon", "“", "”", -1, 1)]
    [InlineData("This Dragon", "“", "”", 1, 1)]
    [InlineData("This permanent", "“", "”", 0, 0)]
    [InlineData("This permanent", "\"", "\"", -1, 1)]
    [InlineData("This permanent", "\"", "\"", 1, 1)]
    [InlineData("This creature", "“", "”", 0, 0)]
    [InlineData("This creature", "\"", "\"", 1, 1)]
    [InlineData("This Dragon", null, null, 0, 2)]
    public async Task PrintedPumpsAndInstalledFramesAgree(string self, string? open, string? close, int position, int expected)
    {
        var pump = $"{{R}}: {self} gets +1/+0 until end of turn.";
        var grant = $"Other Dragons you control have {open}Flying\n{pump}\nHaste.{close}";
        var oracle = open is null ? $"{pump}\n{pump}" : position switch
        {
            -1 => $"{pump}\n{grant}",
            1 => $"{grant}\n{pump}",
            _ => grant,
        };
        var row = new CardEntity
        {
            Name = "Fixture Dragon",
            TypeLine = "Creature — Dragon",
            Layout = "normal",
            ManaCost = "{1}{R}",
            Power = "2",
            Toughness = "2",
            OracleText = oracle,
        };
        using var game = new TestGame();
        var factory = new ScryfallCardFactory(new EmbeddedCardRepository(() => [row]), effects: game.Services.Effects);
        var source = (Permanent)game.Place(game.Alice, factory.Create(row.Name, game.Alice));
        var abilities = source.Abilities.OfType<ActivatedAbility>().ToArray();
        var definitions = PrintedLines.Of(row).Select(printed => Reader.Read(row, printed))
            .OfType<LineReading>().Select(reading => Reader.Define(reading)!.Value.Single()).ToArray();

        definitions.Should().HaveCount(expected);
        abilities.Select(ability => ability.Definition).Should().Equal(definitions);
        if (open is null)
            DefinitionGenerator.Generate(row).Card!.Definition.Faces[0].Abilities.Should().Equal(definitions);

        foreach (var ability in abilities)
        {
            game.AddMana(game.Alice, "{R}");
            (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
            game.Alice.ManaPool.IsEmpty.Should().BeTrue();
            await game.ResolveAsync();
        }
        Stats(source).Should().Be((2 + expected, 2));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SteelHellkiteCastsAndPumpsInAStrictCommanderGame(int seats)
    {
        const string commander = "Lathliss, Dragon Queen";
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Hellkite], repo, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Hellkite, 1), new("Mountain", 98)], [],
            GameFormat.Commander, repo, seats).Should().BeEmpty();
        using var game = new TestGame(alice: new(Commanders: [commander]), bob: new(Commanders: ["Ghalta, Primal Hunger"]),
            carol: seats == 4 ? new(Commanders: ["Tasigur, the Golden Fang"]) : null,
            dave: seats == 4 ? new(Commanders: ["Aurelia, the Warleader"]) : null,
            format: GameFormat.Commander, playersGame: true);
        var card = (Permanent)game.Place(game.Alice, Hellkite, ZoneType.Hand);
        game.AddMana(game.Alice, "{6}");
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Battlefield);

        var reading = Reading(Hellkite);
        await PayAndActivate(game, game.Alice, card, reading);
        await PayAndActivate(game, game.Alice, card, reading);
        await game.ResolveAsync();

        Stats(card).Should().Be((7, 5));
        card.HasEffectiveKeyword("Flying").Should().BeTrue();
        card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle(ability => ability.OnceEachTurn);
    }

    [Fact]
    public async Task RepeatedPumpsPayIndependently_AndCleanupKeepsOtherPowerAndToughness()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        game.SetTurn(game.Bob);
        var card = (Permanent)game.Place(game.Alice, Hellkite);
        var lord = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.Lord(lord, CardSubtype.Dragon, power: 1, toughness: 2));
        CountersService.Add(card, CounterType.PlusOnePlusOne, 1);
        var reading = Reading(Hellkite);
        var pump = PumpAbility(card, reading);
        game.AddMana(game.Alice, "{1}");
        (await game.ActivateAsync(game.Alice, pump)).Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(1);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        card.IsTapped.Should().BeFalse();
        game.AddMana(game.Alice, "{3}");
        (await game.ActivateAsync(game.Alice, pump)).Should().BeTrue();
        (await game.ActivateAsync(game.Alice, pump)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        game.Services.Stack.Count.Should().Be(2);
        Stats(card).Should().Be((7, 8));
        await ScenarioKit.Cast(game, game.Carol, "Tale's End", "1U", game.Services.Stack.Top!);
        var before = game.Services.Effects.RegisteredEffects.Count;
        await game.ResolveAsync();
        Stats(card).Should().Be((8, 8));
        game.Services.Effects.RegisteredEffects.Should().HaveCount(before + 1);

        await PayAndActivate(game, game.Alice, pump, reading);
        await game.ResolveAsync();
        Stats(card).Should().Be((9, 8));
        game.Services.Effects.RegisteredEffects.Should().HaveCount(before + 2);
        await game.RunTurnAsync(game.Bob);

        Stats(card).Should().Be((7, 8));
        card.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        game.Services.Effects.RegisteredEffects.Should().HaveCount(before);
    }

    [Theory]
    [InlineData(ZoneType.Battlefield)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Graveyard)]
    public async Task AWaitingPumpFollowsTheObjectThroughControlChanges(ZoneType destination)
    {
        using var game = Table.New(Variant.ThreeSeats);
        var card = (Permanent)game.Place(game.Alice, Hellkite);
        var original = card.Ref;
        await PayAndActivate(game, game.Alice, card, Reading(Hellkite));
        if (destination == ZoneType.Battlefield)
            game.Services.Effects.Register(ControlEffects.Gain(card, game.Carol));
        else
            game.Leave(card, destination);

        await game.ResolveAsync();

        card.Zone.Should().Be(destination);
        if (destination == ZoneType.Battlefield)
        {
            card.Controller.Should().BeSameAs(game.Carol);
            card.Ref.Should().Be(original);
            Stats(card).Should().Be((6, 5));
        }
        else
        {
            card.Ref.Should().NotBe(original);
            Stats(card).Should().Be((5, 5));
        }
    }

    [Fact]
    public async Task ARealCauldronGrantPumpsItsNewBearer()
    {
        using var game = Table.New(Variant.ThreeSeats);
        var cauldron = (Permanent)game.Place(game.Alice, "Agatha's Soul Cauldron");
        var card = (Permanent)game.Place(game.Bob, Hellkite, ZoneType.Graveyard);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var exile = cauldron.Abilities.OfType<ActivatedAbility>().Single(ability => ability.TargetRequests.Count == 1);
        (await game.ActivateAsync(game.Alice, exile, card)).Should().BeTrue();
        game.Script(game.Alice).QueueTargets([bear]);
        await game.ResolveAsync();
        card.Zone.Should().Be(ZoneType.Exile);
        Stats(bear).Should().Be((3, 3));

        var reading = Reading(Hellkite);
        var grant = bear.Abilities.OfType<ActivatedAbility>()
            .Single(ability => ability.Definition == Reader.Define(reading)!.Value.Single());
        grant.Source.Should().BeSameAs(bear);
        await PayAndActivate(game, game.Alice, grant, reading);
        await game.ResolveAsync();

        Stats(bear).Should().Be((4, 3));
        Stats(card).Should().Be((5, 5));
    }
}
