using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>CR 614.12, 702.155. An entry that comes through a resolving effect asks the
/// "as it enters" choice (#4801).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ReadAheadEntryInAGameTests
{
    [Fact]
    public async Task SneakAttack_AsksPlagueEngineersCreatureType()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Plague Engineer"], Battlefield: ["Sneak Attack", "Mountain"]),
            new Seat());
        var sneak = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Sneak Attack");
        var engineer = table.In(table.Alice, ZoneType.Hand, "Plague Engineer");
        var activated = false;

        await table.RunAsync(table.InMain(() =>
        {
            if (activated) return null;
            activated = true;
            return new ActivateAbilityCommand(sneak.InstanceId, sneak.Abilities.OfType<ActivatedAbility>().Single().Id);
        }));

        table.Problems.Should().BeEmpty();
        table.ChoiceSkips.Should().BeEmpty();
        table.Prompts.Should().Contain(p => (p.Label ?? "").Contains("choose a creature type", StringComparison.Ordinal));
        engineer.Zone.Should().Be(ZoneType.Graveyard, "it is sacrificed at the next end step");
    }

    [Fact]
    public async Task WhirOfInvention_AsksPithingNeedlesName()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Whir of Invention"], Battlefield: ["Island", "Island", "Island", "Island"],
                Library: ["Pithing Needle"]),
            new Seat());
        var whir = table.In(table.Alice, ZoneType.Hand, "Whir of Invention");
        var needle = table.In(table.Alice, ZoneType.Library, "Pithing Needle");

        await table.RunAsync(table.InMain(() => LiveTable.Cast(whir, x: 1)));

        table.Problems.Should().BeEmpty();
        needle.Zone.Should().Be(ZoneType.Battlefield);
        table.ChoiceSkips.Should().BeEmpty();
        table.Prompts.Should().Contain(p => (p.Label ?? "").Contains("Pithing Needle", StringComparison.Ordinal)
            && (p.Label ?? "").Contains("name", StringComparison.OrdinalIgnoreCase));
    }

    private const string War = "The Elder Dragon War";
    private const string Founding = "Founding the Third Path";
    private static readonly string[] Mountains = ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain"];

    [Theory]
    [InlineData("Malfunctioning Holodeck", War)]
    [InlineData("Temporary Lockdown", Founding)]
    public async Task ASourceBoundExileAsksTheReturningSagasOwnerForItsChapter(string route, string saga)
    {
        var table = LiveTable.Create(new Seat(Hand: [route, "Disenchant"],
            Battlefield: Enumerable.Repeat("Plains", 6).ToArray()), new Seat(Battlefield: [saga]));
        var source = table.In(table.Alice, ZoneType.Hand, route);
        var held = (Permanent)table.In(table.Bob, ZoneType.Battlefield, saga);
        table.ModeAnswer = 1;
        table.PreferTargets.Add(held.InstanceId);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(source), () =>
        {
            held.Zone.Should().Be(ZoneType.Exile);
            table.PreferTargets.Clear();
            table.PreferTargets.Add(source.InstanceId);
            return Cast(table, "Disenchant");
        }));

        table.Problems.Should().BeEmpty();
        table.Prompts.Where(p => p.Label?.Contains("Read ahead", StringComparison.Ordinal) == true)
            .Select(p => p.PlayerId).Should().Equal(table.Bob.Id);
        held.Zone.Should().Be(ZoneType.Battlefield);
        held.SagaState!.LoreCounters.Should().Be(2);
    }

    /// <summary>CR 702.155a, 715.3b. Each playable route that can bring a printed Saga in asks, and it
    /// enters with that many lore counters.</summary>
    [Theory]
    [InlineData("Kodama of the East Tree")]
    [InlineData("Broodcaller Scourge")]
    [InlineData("Chaos Warp")]
    [InlineData("Matter Reshaper")]
    [InlineData("Tameshi, Reality Architect")]
    [InlineData("Sheltered by Ghosts")]
    [InlineData("Obzedat's Aid")]
    [InlineData("Profound Journey")]
    [InlineData("Campus Renovation")]
    [InlineData("Flicker")]
    [InlineData("Flicker of Fate")]
    [InlineData("Scrollshift")]
    [InlineData("Temporal Tribulation")]
    [InlineData("Felidar Guardian")]
    [InlineData("Flickerwisp")]
    [InlineData("Glimmerpoint Stag")]
    [InlineData("Ghost of Illyria")]
    [InlineData("Displacer Kitten")]
    [InlineData("Archon of Falling Stars")]
    [InlineData("Harnessed Snubhorn")]
    [InlineData("Silent Sentinel")]
    [InlineData("Squall, SeeD Mercenary")]
    [InlineData("Sun Titan")]
    [InlineData("Thran Temporal Gateway")]
    [InlineData("Rescue Skiff")]
    [InlineData("Oblivion Ring")]
    [InlineData("Leonin Relic-Warder")]
    public async Task ASagaPutInByARouteAsksForItsChapter(string route)
    {
        var sagas = Enumerable.Repeat(route is "Matter Reshaper" ? Founding : War, 12).ToArray();
        var table = route switch
        {
            "Kodama of the East Tree" => Table(new Seat(Hand: [War, "Hill Giant"], Battlefield: [route, .. Mountains])),
            "Broodcaller Scourge" => Table(new Seat(Hand: [War], Battlefield: [route])),
            "Chaos Warp" => Table(new Seat(Hand: [route], Battlefield: Mountains, Library: sagas, Wastes: 0)),
            "Matter Reshaper" => Table(new Seat(Hand: ["Lightning Bolt"], Battlefield: [route, "Mountain"], Library: sagas, Wastes: 0)),
            "Tameshi, Reality Architect" => Table(new Seat(Battlefield: [route, "Plains", "Plains", "Plains", "Plains"], Graveyard: [Founding])),
            "Rescue Skiff" or "Campus Renovation" => Table(new Seat(Hand: [route], Battlefield: ["Plains", .. Mountains], Graveyard: [War])),
            "Obzedat's Aid" => Table(new Seat(Hand: [route], Battlefield: ["Plains", "Swamp", .. Mountains], Graveyard: [War])),
            "Profound Journey" => Table(new Seat(Hand: [route], Battlefield: ["Plains", "Plains", .. Mountains], Graveyard: [War])),
            "Flicker" or "Flicker of Fate" => Table(new Seat(Hand: [route], Battlefield: [War, "Plains", "Plains"])),
            "Scrollshift" => Table(new Seat(Hand: [route], Battlefield: [War, "Plains", "Plains", "Plains"])),
            "Temporal Tribulation" => Table(new Seat(Hand: [route], Battlefield: [War, "Mind Stone", "Island", "Island", "Island"])),
            "Felidar Guardian" or "Flickerwisp" or "Glimmerpoint Stag" or "Ghost of Illyria" =>
                Table(new Seat(Hand: [route], Battlefield: [War, "Plains", "Plains", "Plains", "Plains"])),
            "Archon of Falling Stars" => Table(new Seat(Hand: ["Murder"], Battlefield: [route, "Swamp", "Swamp", "Swamp"], Graveyard: [War])),
            "Harnessed Snubhorn" or "Silent Sentinel" => Table(new Seat(Battlefield: [route], Graveyard: [War])),
            // These routes require mana value 3 or less.
            "Squall, SeeD Mercenary" or "Sun Titan" => Table(new Seat(Battlefield: [route], Graveyard: [Founding])),
            "Thran Temporal Gateway" => Table(new Seat(Hand: [War], Battlefield: [route, .. Mountains])),
            // The War's chapter I would kill the 2/2 before anything is cast.
            "Displacer Kitten" => Table(new Seat(Hand: ["Mind Stone"], Battlefield: [route, Founding, "Island", "Island"])),
            "Oblivion Ring" or "Leonin Relic-Warder" => LiveTable.Create(
                new Seat(Hand: [route, Remover(route)],
                    Battlefield: ["Plains", "Plains", "Plains", "Plains", "Swamp", "Swamp", "Swamp", "Swamp"]),
                new Seat(Battlefield: [War])),
            _ => LiveTable.Create(
                new Seat(Hand: [route, "Lightning Bolt"], Battlefield: ["Grizzly Bears", "Plains", "Plains", "Mountain"]),
                new Seat(Battlefield: [War])),
        };
        table.ModeAnswer = 1;
        var step = 0;

        switch (route)
        {
            case "Kodama of the East Tree":
                await table.RunAsync(table.InMain(() => Cast(table, "Hill Giant")));
                break;
            case "Broodcaller Scourge":
                table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, route).InstanceId);
                await table.RunAsync(_ => null);
                break;
            case "Archon of Falling Stars":
                table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, route).InstanceId);
                table.PreferTargets.Add(table.In(table.Alice, ZoneType.Graveyard, War).InstanceId);
                await table.RunAsync(table.InMain(() => Cast(table, "Murder")));
                break;
            case "Harnessed Snubhorn" or "Silent Sentinel":
                table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, route).InstanceId);
                table.PreferTargets.Add(table.In(table.Alice, ZoneType.Graveyard, War).InstanceId);
                await table.RunAsync(_ => null);
                break;
            case "Squall, SeeD Mercenary" or "Sun Titan":
                table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, route).InstanceId);
                table.PreferTargets.Add(table.In(table.Alice, ZoneType.Graveyard, Founding).InstanceId);
                await table.RunAsync(_ => null);
                break;
            case "Chaos Warp":
                table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, "Mountain").InstanceId);
                await table.RunAsync(table.InMain(() => Cast(table, route)));
                break;
            case "Matter Reshaper":
                table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, route).InstanceId);
                await table.RunAsync(table.InMain(() => Cast(table, "Lightning Bolt")));
                break;
            case "Tameshi, Reality Architect":
                var tameshi = (Permanent)table.In(table.Alice, ZoneType.Battlefield, route);
                table.XAnswer = 2;
                table.PreferTargets.Add(table.In(table.Alice, ZoneType.Graveyard, Founding).InstanceId);
                await table.RunAsync(table.InMain(() => step++ > 0 ? null
                    : new ActivateAbilityCommand(tameshi.InstanceId, tameshi.Abilities.OfType<ActivatedAbility>().Single().Id)));
                break;
            case "Thran Temporal Gateway":
                var gateway = (Permanent)table.In(table.Alice, ZoneType.Battlefield, route);
                await table.RunAsync(table.InMain(() => step++ > 0 ? null
                    : new ActivateAbilityCommand(gateway.InstanceId, gateway.Abilities.OfType<ActivatedAbility>().Single().Id)));
                break;
            case "Obzedat's Aid" or "Profound Journey" or "Rescue Skiff" or "Campus Renovation":
                table.PreferTargets.Add(table.In(table.Alice, ZoneType.Graveyard, War).InstanceId);
                await table.RunAsync(table.InMain(() => Cast(table, route)));
                break;
            case "Flicker" or "Flicker of Fate" or "Scrollshift" or "Temporal Tribulation":
                table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, War).InstanceId);
                if (route == "Temporal Tribulation")
                    table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, "Mind Stone").InstanceId);
                await table.RunAsync(table.InMain(() => Cast(table, route)));
                break;
            case "Felidar Guardian" or "Flickerwisp" or "Glimmerpoint Stag" or "Ghost of Illyria" or "Displacer Kitten":
                table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, route == "Displacer Kitten" ? Founding : War).InstanceId);
                await table.RunAsync(table.InMain(() => Cast(table, route == "Displacer Kitten" ? "Mind Stone" : route)));
                break;
            case "Oblivion Ring" or "Leonin Relic-Warder":
                var printed = table.In(table.Bob, ZoneType.Battlefield, War);
                table.PreferTargets.Add(printed.InstanceId);
                await table.RunAsync(table.InMain(() => Cast(table, route), () =>
                {
                    printed.Zone.Should().Be(ZoneType.Exile);
                    table.PreferTargets.Clear();
                    table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, route).InstanceId);
                    return Cast(table, Remover(route));
                }));
                break;
            default:
                var war = table.In(table.Bob, ZoneType.Battlefield, War);
                var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
                table.PreferTargets.Add(bears.InstanceId);
                table.PreferTargets.Add(war.InstanceId);
                await table.RunAsync(table.InMain(() => Cast(table, route), () =>
                {
                    table.PreferTargets.Clear();
                    table.PreferTargets.Add(bears.InstanceId);
                    return Cast(table, "Lightning Bolt");
                }));
                break;
        }

        table.Problems.Should().BeEmpty();
        var seat = route is "Sheltered by Ghosts" or "Oblivion Ring" or "Leonin Relic-Warder" ? table.Bob : table.Alice;
        var saga = seat.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.HasType(CardType.Enchantment) && p.SagaState is not null)
            .Should().ContainSingle(route).Subject;
        saga.SagaState!.LoreCounters.Should().Be(2, "chapter II was chosen");
    }

    /// <summary>CR 707.5, 702.155a. A Saga can qualify while animated or by having entered this turn.</summary>
    [Theory]
    [InlineData("Dominion Saboteur", "4U", true)]
    [InlineData("Sakashima's Protege", "4UU", false)]
    public async Task AQualifiedSagaCopy_AsksForItsChapter(string route, string mana, bool animate)
    {
        using var game = NodePilot.Table.New();
        game.SetTurn(game.Alice);
        Card donor;
        if (animate)
        {
            game.Place(game.Alice, "Bello, Bard of the Brambles");
            donor = game.Place(game.Alice, War);
            ((Permanent)donor).IsEffectivelyCreature().Should().BeTrue();
        }
        else
        {
            game.Script(game.Bob).QueueMode(0);
            donor = await game.EnterAsync(game.Bob, War);
            await game.ResolveAsync();
        }

        game.Script(game.Alice).QueueFromPile(choices => Assert.Single(choices, candidate => ReferenceEquals(candidate, donor)));
        game.Script(game.Alice).QueueMode(1);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, route, mana);
        await game.ResolveAsync();

        copy.GetEffectiveName().Should().Be(War);
        copy.SagaState!.LoreCounters.Should().Be(2, "the copy's controller chose chapter II");
    }

    /// <summary>CR 603.4, 702.155a: a return behind an intervening "if". The Rallier's own Bears die first, and the
    /// Choir's controller has creatures with three different powers.</summary>
    [Theory]
    [InlineData("Renegade Rallier")]
    [InlineData("Redemption Choir")]
    public async Task AConditionedReturnAsksTheSagaForItsChapter(string route)
    {
        var table = Table(new Seat(Hand: [route, "Lightning Bolt"], Graveyard: [Founding], Battlefield:
            ["Memnite", "Grizzly Bears", "Hill Giant", "Plains", "Plains", "Plains", "Plains", "Forest", "Forest", "Mountain"]));
        table.ModeAnswer = 1;
        var saga = table.In(table.Alice, ZoneType.Graveyard, Founding);
        var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        Func<GameCommand?> returns = () =>
        {
            table.PreferTargets.Clear();
            table.PreferTargets.Add(saga.InstanceId);
            return Cast(table, route);
        };
        Func<GameCommand?> kill = () =>
        {
            table.PreferTargets.Add(bears.InstanceId);
            return Cast(table, "Lightning Bolt");
        };

        await table.RunAsync(route == "Renegade Rallier" ? table.InMain(kill, returns) : table.InMain(returns));

        table.Problems.Should().BeEmpty();
        var returned = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.SagaState is not null)
            .Should().ContainSingle(route).Subject;
        returned.SagaState!.LoreCounters.Should().Be(2, "chapter II was chosen");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WiccanReturnsTheExiledSagaToItsOwnerAndAsksForItsChapter(int seats)
    {
        const string wiccan = "Wiccan, Rising Magician";
        var alice = new Seat(Hand: ["Mind Stone"], Battlefield: [wiccan, "Island", "Island"]);
        var bob = new Seat(Battlefield: [War]);
        var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
        var saga = table.In(table.Bob, ZoneType.Battlefield, War);
        table.PreferTargets.Add(saga.InstanceId);
        table.ModeAnswer = 1;

        // CR 603.7, 702.155a, 715.3b: the delayed return uses the owner's choice on the awaited entry.
        await table.RunAsync(table.InMain(() => Cast(table, "Mind Stone"), () =>
        {
            saga.Zone.Should().Be(ZoneType.Exile);
            return null;
        }));

        table.Problems.Should().BeEmpty();
        var returned = table.In(table.Bob, ZoneType.Battlefield, War).Should().BeAssignableTo<Permanent>().Subject;
        returned.Controller.Should().BeSameAs(table.Bob);
        returned.SagaState!.LoreCounters.Should().Be(2);
    }

    /// <summary>CR 602.2b, 702.155a, 715.3b. Ghen sacrifices an enchantment as a cost.
    /// The targeted Saga asks its controller for a chapter as the ability resolves.</summary>
    [Fact]
    public async Task GhenReturnsASagaAndAsksForItsChapter()
    {
        var table = Table(new Seat(Battlefield: ["Ghen, Arcanum Weaver", "Seal of Fire", "Mountain", "Plains", "Swamp"],
            Graveyard: [War]));
        var ghen = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Ghen, Arcanum Weaver");
        var seal = table.In(table.Alice, ZoneType.Battlefield, "Seal of Fire");
        var war = (Permanent)table.In(table.Alice, ZoneType.Graveyard, War);
        table.PreferTargets.Add(war.InstanceId);
        table.ModeAnswer = 1;

        await table.RunAsync(table.InMain(() =>
            new ActivateAbilityCommand(ghen.InstanceId, ghen.Abilities.OfType<ActivatedAbility>().Single().Id)));

        table.Problems.Should().BeEmpty();
        table.ChoiceSkips.Should().BeEmpty();
        seal.Zone.Should().Be(ZoneType.Graveyard);
        table.Prompts.Should().ContainSingle(p => (p.Label ?? "").Contains("Read ahead", StringComparison.Ordinal))
            .Which.PlayerId.Should().Be(table.Alice.Id);
        war.Zone.Should().Be(ZoneType.Battlefield);
        war.SagaState!.LoreCounters.Should().Be(2, "chapter II was chosen");
    }

    [Fact]
    public async Task KickedSunBlessedHealer_ReturnsASagaAndAsksForItsChapter()
    {
        var table = Table(new Seat(Hand: ["Sun-Blessed Healer"],
            Battlefield: ["Plains", "Plains", "Plains", "Plains"], Graveyard: [Founding]));
        var healer = table.In(table.Alice, ZoneType.Hand, "Sun-Blessed Healer");
        var saga = (Permanent)table.In(table.Alice, ZoneType.Graveyard, Founding);
        table.PreferTargets.Add(saga.InstanceId);
        table.ModeAnswer = 1;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(healer) with { CastOptionId = CastOptions.KickedId }));

        table.Problems.Should().BeEmpty();
        table.Prompts.Should().ContainSingle(p => p.Label != null && p.Label.Contains("Read ahead", StringComparison.Ordinal))
            .Which.PlayerId.Should().Be(table.Alice.Id);
        saga.Zone.Should().Be(ZoneType.Battlefield);
        saga.SagaState!.LoreCounters.Should().Be(2, "chapter II was chosen (CR 702.155)");
    }

    /// <summary>CR 614.12, 707.5, 702.155a. A permanent that enters as a copy of a Saga asks for the copy's chapter.</summary>
    [Theory]
    [InlineData("Copy Enchantment")]
    [InlineData("Mirrormade")]
    [InlineData("Clever Impersonator")]
    public async Task ASagaCopiedAsItEnters_AsksForItsChapter(string route)
    {
        var table = LiveTable.Create(
            new Seat(Hand: [route], Battlefield: ["Island", "Island", "Island", "Island", "Island"]),
            new Seat(Battlefield: [War]));
        table.ModeAnswer = 1;

        await table.RunAsync(table.InMain(() => Cast(table, route)));

        table.Problems.Should().BeEmpty();
        var saga = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.SagaState is not null)
            .Should().ContainSingle(route).Subject;
        saga.SagaState!.LoreCounters.Should().Be(2, "chapter II was chosen");
    }

    /// <summary>CR 702.155a, 715.3b. Cast, with chapters the engine reads: only the chosen chapter
    /// triggers. This Saga prints no read ahead: it has it from Barbara
    /// Wright (a printed one is played by <c>ElderDragonWarInAGameTests</c>).</summary>
    [Fact]
    public async Task ACastReadAheadSaga_EntersAtTheChosenChapter_AndSkipsTheOnesBefore()
    {
        var table = Table(new Seat(Hand: ["Fable of the Mirror-Breaker"], Battlefield: ["Barbara Wright", .. Mountains]));
        table.ModeAnswer = 1;
        var fable = (Permanent)table.In(table.Alice, ZoneType.Hand, "Fable of the Mirror-Breaker");

        await table.RunAsync(table.InMain(() => LiveTable.Cast(fable)));

        table.Problems.Should().BeEmpty();
        fable.SagaState!.LoreCounters.Should().Be(2);
        table.Alice.Zones.Battlefield.GetCards().Should().NotContain(c => c.Name.Contains("Goblin"),
            "chapter I, which makes the token, was skipped");
    }

    /// <summary>CR 104.3a. Conceding at the question ends the game; no chapter is picked for the player.</summary>
    [Fact]
    public async Task ConcedingAtTheQuestion_PicksNoChapter()
    {
        var table = Table(new Seat(Hand: [War, "Hill Giant"], Battlefield: ["Kodama of the East Tree", .. Mountains]));
        var war = (Permanent)table.In(table.Alice, ZoneType.Hand, War);
        table.Observe = p =>
        {
            if (p.Label?.Contains("Read ahead", StringComparison.Ordinal) == true) _ = table.Facade.ConcedeAsync(p.PlayerId);
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Hill Giant"))));

        table.Problems.Should().OnlyContain(p => p.Contains("conceded", StringComparison.Ordinal),
            "the only refused answer is the one sent after the concession");
        war.Zone.Should().NotBe(ZoneType.Battlefield);
    }

    /// <summary>CR 110.2, 614.12. The player it enters under chooses, not the owner of what it copies.</summary>
    [Fact]
    public async Task ACopyUnderAnotherPlayersControl_IsAskedOfThatPlayer()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Doppelgang"], Battlefield: ["Forest", "Forest", "Forest", "Island", "Island"]),
            new Seat(Battlefield: [War]));
        table.ModeAnswer = 2;
        table.PreferTargets.Add(table.In(table.Bob, ZoneType.Battlefield, War).InstanceId);
        var asked = new List<Guid>();
        table.Observe = p => { if (p.Label?.Contains("Read ahead", StringComparison.Ordinal) == true) asked.Add(p.PlayerId); };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Doppelgang"), x: 1)));

        table.Problems.Should().BeEmpty();
        asked.Should().Equal([table.Alice.Id]);
    }

    /// <summary>CR 614.12, 702.155a, 707.2. Will of the Temur makes a token copy of another player's Saga, and Esika's
    /// Chariot copies that token as it attacks: the player who makes each token chooses its chapter.</summary>
    [Fact]
    public async Task ATokenCopyOfASaga_AndACopyOfThatToken_EachAskForTheirChapter()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Will of the Temur"],
                Battlefield: ["Esika's Chariot", "Colossal Dreadmaw", .. Enumerable.Repeat("Island", 6)]),
            new Seat(Battlefield: [War]));
        var chariot = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Esika's Chariot");
        var war = (Permanent)table.In(table.Bob, ZoneType.Battlefield, War);
        table.PreferTargets.AddRange([war.InstanceId, table.In(table.Alice, ZoneType.Battlefield, "Colossal Dreadmaw").InstanceId]);
        table.Attack.Add(chariot.InstanceId);
        var asked = new List<Guid>();
        table.Observe = p =>
        {
            var chapter = p.Label?.Contains("Read ahead", StringComparison.Ordinal) == true;
            if (chapter) asked.Add(p.PlayerId);
            table.ModeAnswer = chapter && asked.Count == 1 ? 1 : 0;
        };

        await table.RunAsync(table.InMain(() => Cast(table, "Will of the Temur"),
            () => new ActivateAbilityCommand(chariot.InstanceId, chariot.Abilities.OfType<ActivatedAbility>()
                .Single(a => a.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true).Id)));

        table.Problems.Should().BeEmpty();
        asked.Should().Equal(table.Alice.Id, table.Alice.Id);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(p => p.IsToken && p.SagaState is not null).Select(p => p.SagaState!.LoreCounters)
            .Should().BeEquivalentTo([2, 1], "II was chosen for the first token and I for its copy");
    }

    [Fact]
    public async Task ASagaTokenCopiedWhenSpecimenCollectorDiesAsksForItsChapter()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Will of the Temur"],
                Battlefield: ["Specimen Collector", .. Enumerable.Repeat("Island", 6)]),
            new Seat(Battlefield: [War]));
        table.PreferTargets.Add(table.In(table.Bob, ZoneType.Battlefield, War).InstanceId);
        var asked = new List<Guid>();
        table.Observe = prompt =>
        {
            var chapter = prompt.Label?.Contains("Read ahead", StringComparison.Ordinal) == true;
            if (chapter) asked.Add(prompt.PlayerId);
            table.ModeAnswer = chapter && asked.Count == 2 ? 1 : 0;
        };

        // The first copy's chapter I deals 2 to each creature. The Collector dies and copies that token.
        await table.RunAsync(table.InMain(() => Cast(table, "Will of the Temur")));

        table.Problems.Should().BeEmpty();
        asked.Should().Equal(table.Alice.Id, table.Alice.Id);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(card => card.IsToken && card.SagaState is not null)
            .Select(card => card.SagaState!.LoreCounters).Should().BeEquivalentTo([1, 2]);
    }

    /// <summary>CR 614.12, 702.155a, 707.2. Jurati copies an artifact token as its combat hit resolves, x makes a token Saga an artifact: its controller chooses the copy's chapter.</summary>
    [Fact]
    public async Task ASagaTokenCopiedByACombatHit_AsksForItsChapter()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Will of the Temur"],
                Battlefield: ["Jurati, Cordial Queen", "Liquimetal Coating", .. Enumerable.Repeat("Island", 6)]),
            new Seat(Battlefield: [War]));
        table.PreferTargets.Add(table.In(table.Bob, ZoneType.Battlefield, War).InstanceId);
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, "Jurati, Cordial Queen").InstanceId);
        var asked = new List<Guid>();
        table.Observe = p =>
        {
            var chapter = p.Label?.Contains("Read ahead", StringComparison.Ordinal) == true;
            if (chapter) asked.Add(p.PlayerId);
            table.ModeAnswer = chapter ? 1 : 0;
        };

        var coating = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Liquimetal Coating");

        await table.RunAsync(table.InMain(() => Cast(table, "Will of the Temur"), () =>
        {
            table.PreferTargets.Clear();
            table.PreferTargets.Add(table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.IsToken).InstanceId);
            return new ActivateAbilityCommand(coating.InstanceId, coating.Abilities.OfType<ActivatedAbility>().Single().Id);
        }));

        table.Problems.Should().BeEmpty();
        asked.Should().Equal(table.Alice.Id, table.Alice.Id);
    }

    [Fact]
    public async Task ASagaTokenCopiedByACreatureCast_AsksForItsChapter()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var coating = (Permanent)game.Place(you, "Liquimetal Coating");
        game.Place(you, "Oltec Matterweaver");
        var original = game.Place(game.Bob, War);
        var script = game.Script(you);
        script.QueueTargets([original]);
        var doppelgang = game.Place(you, "Doppelgang", ZoneType.Hand);
        await ScenarioKit.CastForX(game, you, doppelgang, 1, "CCCGU");
        script.QueueMode(1);
        await game.ResolveAsync();
        var first = Assert.Single(SagaTokens());
        Assert.Equal(2, first.SagaState!.LoreCounters);

        Assert.True(await game.ActivateAsync(you, coating.Abilities.OfType<ActivatedAbility>().Single(), first));
        await game.ResolveAsync();
        script.QueueMode(1);
        script.QueueTargets([first]);
        script.QueueMode(0);
        await ScenarioKit.Cast(game, you, "Grizzly Bears", "CG");
        await game.ResolveAsync();

        // CR 702.155a, 707.2: the copy starts with its own chosen chapter.
        var copy = Assert.Single(SagaTokens(), card => card != first);
        Assert.Equal(1, copy.SagaState!.LoreCounters);

        IEnumerable<Permanent> SagaTokens() => you.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken && card.SagaState is not null);
    }

    /// <summary>CR 614.12, 702.155a, 707.2. Extravagant Replication copies a Saga at upkeep and its controller chooses
    /// the chapter; the precombat main phase then adds one lore counter (CR 715.3c).</summary>
    [Fact]
    public async Task ASagaCopiedAtUpkeep_AsksForItsChapter()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Extravagant Replication", War]), new Seat());
        table.PreferTargets.Add(table.In(table.Alice, ZoneType.Battlefield, War).InstanceId);
        var asked = new List<Guid>();
        table.Observe = p => { if (p.Label?.Contains("Read ahead", StringComparison.Ordinal) == true) asked.Add(p.PlayerId); };

        await table.RunAsync(_ => null);

        table.Problems.Should().BeEmpty();
        asked.Should().Equal([table.Alice.Id]);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should()
            .ContainSingle(p => p.IsToken && p.SagaState != null).Which.SagaState!.LoreCounters.Should().Be(2, "I was chosen");
    }

    [Fact]
    public async Task ASagaThatEntersAsADragon_IsCopiedAndAsksForItsChapter()
    {
        const string miirym = "Miirym, Sentinel Wyrm";
        var table = LiveTable.Create(new Seat(Hand: [War],
            Battlefield: [miirym, "Bello, Bard of the Brambles", "Mountain", "Mountain", "Mountain", "Mountain"]), new Seat());
        using var facade = table.Facade;
        var watcher = (Permanent)table.In(table.Alice, ZoneType.Battlefield, miirym);
        // CR 603.6a, 702.155a, 707.2. The layer effect makes the entering Saga a Dragon.
        facade.Services.Effects.Register(TypeEffects.AddSubtypeToPermanents(watcher,
            ObjectFilter.Is(CardType.Enchantment), CardSubtype.Dragon));
        table.ModeAnswer = 1;

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, War))));

        table.Problems.Should().BeEmpty();
        table.Prompts.Where(p => p.Label?.Contains("Read ahead", StringComparison.Ordinal) == true)
            .Select(p => p.PlayerId).Should().Equal(table.Alice.Id, table.Alice.Id);
        table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Should().ContainSingle(p => p.IsToken && p.Name == War)
            .Which.SagaState!.LoreCounters.Should().Be(2);
    }

    /// <summary>CR 101.4, 610.3, 614.12, 702.155a. One sweep ends both exiles, so the Sagas of two players come
    /// back in one event: each player is asked for their own Saga, in turn order, whatever was exiled first.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TwoSagasOfTwoPlayersReturningTogether_AskEachPlayerInTurnOrder(int seats)
    {
        var alice = new Seat(Hand: ["Sheltered by Ghosts", "Sheltered by Ghosts", "Wrath of God"],
            Battlefield: ["Grizzly Bears", .. Enumerable.Repeat("Plains", 8)]);
        var table = seats == 3
            ? LiveTable.Create(alice, new Seat(Battlefield: [War]), new Seat(Battlefield: [War]))
            : LiveTable.Create(alice, new Seat(Battlefield: [War]), new Seat(), new Seat(Battlefield: [War]));
        var first = table.Bob;
        var last = table.Facade.Seats[^1];
        var firstWar = (Permanent)table.In(first, ZoneType.Battlefield, War);
        var lastWar = (Permanent)table.In(last, ZoneType.Battlefield, War);
        var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var asked = new List<Guid>();
        table.Observe = p =>
        {
            if (p.Label?.Contains("Read ahead", StringComparison.Ordinal) != true) return;
            asked.Add(p.PlayerId);
            table.ModeAnswer = p.PlayerId == first.Id ? 0 : 1;
        };
        GameCommand Shelter(Permanent war)
        {
            table.PreferTargets.Clear();
            table.PreferTargets.AddRange([bears.InstanceId, war.InstanceId]);
            return Cast(table, "Sheltered by Ghosts");
        }

        await table.RunAsync(table.InMain(() => Shelter(lastWar), () => Shelter(firstWar), () =>
        {
            firstWar.Zone.Should().Be(ZoneType.Exile);
            lastWar.Zone.Should().Be(ZoneType.Exile);
            return Cast(table, "Wrath of God");
        }));

        table.Problems.Should().BeEmpty();
        asked.Should().Equal(first.Id, last.Id);
        firstWar.SagaState!.LoreCounters.Should().Be(1);
        lastWar.SagaState!.LoreCounters.Should().Be(2);
    }

    /// <summary>CR 702.155a. In a fork, and a fork of it, the seat's own agent is asked: a scripted one starts at
    /// II, a bot at the final chapter, after which the Saga is sacrificed (CR 715.4). The live game is untouched.</summary>
    [Fact]
    public async Task AForkAsksTheForksAgent()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Kodama of the East Tree");
        var war = game.Place(game.Alice, War, ZoneType.Hand);
        await game.EnterAsync(game.Alice, "Hill Giant");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        var scripted = Fork(game.Game, _ => Scripted());
        var nested = Fork(scripted.Game, _ => Scripted());
        var bot = Fork(game.Game, seat => new BotPlayerAgent(seat, new BotConfig("Burn", RandomSeed: 1, PrioritySearchEnabled: false)));
        var botStarts = new List<int>();
        bot.Bus.Subscribe<CounterAddedEvent>(e => botStarts.Add(e.Amount));
        foreach (var fork in new[] { nested, scripted, bot })
            using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();

        war.Zone.Should().Be(ZoneType.Hand);
        var once = (Permanent)scripted.State.CardMap[war.InstanceId];
        foreach (var saga in new[] { once, (Permanent)nested.State.CardMap[once.InstanceId] })
        {
            saga.Zone.Should().Be(ZoneType.Battlefield);
            saga.SagaState!.LoreCounters.Should().Be(2);
        }
        botStarts.Should().Equal(3);
        bot.State.CardMap[war.InstanceId].Zone.Should().Be(ZoneType.Graveyard);

        static SandboxGame Fork(Majik.Core.Game.Game from, Func<Player, IPlayerAgent> agents)
        {
            var fork = SandboxGame.From(from.Players, new GameRandom(ReplaySeed), agents,
                from.Services.Stack, from.Services.TurnState, EmbeddedCardRepository.Shared);
            fork.State.IsComplete.Should().BeTrue();
            return fork;
        }

        static ScriptedAgent Scripted()
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            agent.QueueYesNo(true);
            agent.QueueFromHand(hand => hand.Single(c => c.Name == War));
            agent.QueueMode(1);
            return agent;
        }
    }

    private const int ReplaySeed = 348925261;

    /// <summary>A game saved while the chapter is asked, and one saved after it, replay to the same game.</summary>
    [Fact]
    public async Task ASaveAtTheQuestion_AndOneAfterIt_ReplayToTheSameGame()
    {
        static GameFacade Position() =>
            Table(new Seat(Hand: [War, "Hill Giant"], Battlefield: ["Kodama of the East Tree", .. Mountains])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var live = Position();
        var giant = live.Alice.Zones.Hand.CardsView.Single(c => c.Name == "Hill Giant");
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(ReplaySeed));
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(giant.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt);
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(giant));
        while (!IsChapter(prompt)) prompt = await Answer(live, prompts, prompt);

        var saves = new List<GameSnapshot> { Save(live) };
        prompt = await Answer(live, prompts, prompt);
        saves.Add(Save(live));
        var expected = Finish(live);

        foreach (var save in saves)
        {
            var replayed = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
            using var replay = await GameFacade.FromSnapshot(save, Position,
                facade => facade.SubscribePrompts(p => replayed.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayed);
            while (replayed.Reader.TryRead(out var later)) restored = later;
            if (ReferenceEquals(save, saves[0]))
            {
                IsChapter(restored).Should().BeTrue();
                await Answer(replay, replayed, restored);
            }
            Finish(replay).Should().Be(expected);
        }

        static bool IsChapter(PromptDto p) => p.Label?.Contains("Read ahead", StringComparison.Ordinal) == true;

        static GameSnapshot Save(GameFacade facade) =>
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;

        static string Finish(GameFacade facade)
        {
            var war = facade.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == War);
            war.SagaState!.LoreCounters.Should().Be(2);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }

        static Task<PromptDto> Next(Channel<PromptDto> from) => from.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> from, PromptDto p, GameCommand? answer = null)
        {
            answer ??= IsChapter(p) ? new ChooseModeCommand(1)
                : p.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)) ? new ChooseYesNoCommand(true)
                : p.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : p.ExpectedKinds.Contains(nameof(ChoiceCommand)) && p.ChoiceView is { } view
                    ? view.Kind == "YesNo" ? new ChoiceCommand(view.Kind, [], YesNo: true)
                        : new ChoiceCommand(view.Kind, [p.ChoiceOptions?.First().Id ?? p.Candidates!.First().InstanceId])
                : SnapshotReplayTests.NextCommand(facade, p);
            await facade.SubmitAsync(answer with { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(from);
        }
    }

    // What makes the card that exiled leave: an enchantment or a creature.
    private static string Remover(string route) => route == "Oblivion Ring" ? "Disenchant" : "Murder";

    private static LiveTable Table(Seat alice) => LiveTable.Create(alice, new Seat());

    private static CastSpellCommand Cast(LiveTable table, string name) =>
        LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, name));
}
