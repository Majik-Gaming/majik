using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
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

    /// <summary>CR 702.155a, 714.3a. Each playable route that can bring a printed Saga in asks, and it
    /// enters with that many lore counters.</summary>
    [Theory]
    [InlineData("Kodama of the East Tree")]
    [InlineData("Broodcaller Scourge")]
    [InlineData("Chaos Warp")]
    [InlineData("Matter Reshaper")]
    [InlineData("Tameshi, Reality Architect")]
    [InlineData("Sheltered by Ghosts")]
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
        var seat = route == "Sheltered by Ghosts" ? table.Bob : table.Alice;
        var saga = seat.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.HasType(CardType.Enchantment) && p.SagaState is not null)
            .Should().ContainSingle(route).Subject;
        saga.SagaState!.LoreCounters.Should().Be(2, "chapter II was chosen");
    }

    /// <summary>CR 702.155a, 714.3a. Cast, with chapters the engine reads: only the chosen chapter
    /// triggers. A printed read-ahead Saga cannot be cast until its chapters are proved (#3845), so this
    /// Saga has read ahead from Barbara Wright.</summary>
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

    private static LiveTable Table(Seat alice) => LiveTable.Create(alice, new Seat());

    private static CastSpellCommand Cast(LiveTable table, string name) =>
        LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, name));
}
