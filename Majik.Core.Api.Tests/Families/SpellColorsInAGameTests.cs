using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class SpellColorsInAGameTests
{
    private static async Task Recolor(TestGame game, string cardName, object target)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(cardName)!;
        var family = new InstructionSpellFamily();
        var reading = family.Read(row, PrintedLines.Of(row).Single(line => line.Number == 1))!;
        var spell = family.DefineSpell(reading)!;
        var definition = CardDefinition.Instant("Recolor", "{U}")
            .Spell(targets => { foreach (var spec in spell.Targets) targets.Target(spec); }, spell.Effect).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
        await CannotBeCounteredGames.Cast(game, game.Alice, card, "U", [target]);
        using var scope = game.Game.EnterScope();
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
    }

    // CR 608.2b, 702.16b: the target is legal when chosen, then protection sees the new color.
    [Theory]
    [InlineData(2, "Thoughtlace", ManaColor.Blue, true)]
    [InlineData(4, "Thoughtlace", ManaColor.Blue, true)]
    [InlineData(2, "Lifelace", ManaColor.Green, false)]
    [InlineData(4, "Lifelace", ManaColor.Green, false)]
    public async Task ProtectionRechecksTheCurrentColorOfTheSpell(int seats, string lace, ManaColor color, bool lives)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var defender = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        defender.AddAbility(new ProtectionAbility("blue"));
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var stackBolt = await CannotBeCounteredGames.Cast(game, game.Bob, bolt, "R", [defender]);
        Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(stackBolt));
        Assert.True(stackBolt.IsTargetLegal(0, game.Context(game.Bob)));

        await Recolor(game, lace, stackBolt);
        Assert.Equal([color], CurrentCharacteristics.Colors(stackBolt));
        Assert.Equal(!lives, stackBolt.IsTargetLegal(0, game.Context(game.Bob)));
        await game.ResolveAsync();

        Assert.Equal(lives ? ZoneType.Battlefield : ZoneType.Graveyard, defender.Zone);
        Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(bolt));
    }

    // CR 400.7a: the permanent spell carries the effect to the battlefield, where a later zone change ends it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePermanentKeepsTheSpellColorUntilItLeaves(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        var creature = (Permanent)game.Place(game.Alice, "Elite Vanguard", ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, game.Alice, creature, "W", []);

        IReadOnlySet<ManaColor>? onEntry = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == creature && move.ToZone == ZoneType.Battlefield)
                onEntry = CurrentCharacteristics.Colors(creature);
        });
        await Recolor(game, "Lifelace", spell);
        await game.ResolveAsync();
        Assert.Equal([ManaColor.Green], onEntry);

        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(creature));
        await ScenarioKit.Cast(game, game.Bob, "Unsummon", "U", creature);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, creature.Zone);
        Assert.Equal([ManaColor.White], CurrentCharacteristics.Colors(creature));
    }

    // CR 707.2: each stack object has its own current colors and only the printed colors are copied.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASpellCopyCanChangeColorIndependentlyAndAForkKeepsBothChanges(int seats)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        game.Game.ObserveCard = (card, zone) => CardObservation.Capture(game.Game, card, zone);
        var creature = game.Place(game.Alice, "Elite Vanguard", ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, game.Alice, creature, "W", []);
        await Recolor(game, "Lifelace", spell);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Bob);
        var copy = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal([ManaColor.White], CurrentCharacteristics.Colors(copy));
        await Recolor(game, "Thoughtlace", copy);

        foreach (var viewer in game.Players)
        {
            Assert.Equal(["Green"], StateSnapshotter.SnapshotStackObjectCore(spell, viewer).Card!.Colors);
            Assert.Equal(["Blue"], StateSnapshotter.SnapshotStackObjectCore(copy, viewer).Card!.Colors);
        }
        var fork = SandboxGame.From(game.Players, new GameRandom(7610), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(Assert.IsType<Spell>(fork.Game.Services.Stack.Top)));
        var branchOriginal = Assert.Single(fork.Game.Services.Stack.GetAll().OfType<Spell>(), item => !item.IsCopy);
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(branchOriginal));

        await game.ResolveAsync();
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(creature));
        var token = Assert.Single(game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>());
        Assert.True(token.IsToken);
        Assert.Equal([ManaColor.Blue], CurrentCharacteristics.Colors(token));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayingAPrioritySnapshotRestoresTheSpellsChangedColor(int seats)
    {
        var table = Position();
        using var game = table.Facade;
        var vanguard = table.In(table.Alice, ZoneType.Hand, "Elite Vanguard");
        var lace = table.In(table.Bob, ZoneType.Hand, "Lifelace");
        GameSnapshot? onStack = null;

        await table.RunAsync(prompt =>
        {
            if (game.LiveStack.Top is Spell spell && spell.Card == vanguard
                && CurrentCharacteristics.Colors(spell).Contains(ManaColor.Green))
                onStack ??= game.SaveSnapshot();

            return prompt.LegalActions?.CastableCardIds.Contains(vanguard.InstanceId) == true
                ? LiveTable.Cast(vanguard)
                : null;
        }, prompt =>
        {
            if (game.LiveStack.Top is not Spell spell || spell.Card != vanguard
                || prompt.LegalActions?.CastableCardIds.Contains(lace.InstanceId) != true)
                return null;
            table.PreferTargets.Add(spell.Id);
            return LiveTable.Cast(lace);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(onStack);
        Assert.Equal(ZoneType.Battlefield, vanguard.Zone);
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(vanguard));
        var serialized = JsonSerializer.Serialize(onStack);
        using var replay = await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(serialized)!,
            () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(Assert.IsType<Spell>(replay.LiveStack.Top)));

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Elite Vanguard"], Battlefield: ["Plains"]);
            var bob = new Seat(Hand: ["Lifelace"], Battlefield: ["Forest"]);
            var position = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            position.KeepOpeningHands = true;
            return position;
        }
    }

    // CR 601.2c and 608.2c: a color restriction can be part of the target or a condition checked on resolution.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task ACounterspellSeesTheColorAtTheTimeSpecifiedByItsWords(int seats, bool colorInTarget)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: seats);
        var opt = game.Place(game.Bob, "Opt", ZoneType.Hand);
        var target = await CannotBeCounteredGames.Cast(game, game.Bob, opt, "U", []);
        var name = colorInTarget ? "Blue Elemental Blast" : "Hydroblast";
        if (colorInTarget) await Recolor(game, "Chaoslace", target);
        game.Script(game.Alice).QueueMode(0);
        var blast = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, blast, target), WatchedAttackCohortInAGameTests.CastRefusals(game));
        if (!colorInTarget) await Recolor(game, "Chaoslace", target);
        var counters = game.Record<SpellCounteredEvent>();
        await game.ResolveAsync();

        Assert.Contains(counters, counter => counter.CounteredSpell == target);
    }

    [Fact]
    public async Task AnUnchangedSpellUsesThePrintedColorsWithoutAdditionalAllocation()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var opt = game.Place(game.Alice, "Opt", ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, game.Alice, opt, "U", []);
        var printed = 0;
        var current = 0;
        var (without, withLookup) = AllocationMeasurement.MeasurePairedBytes(
            () => printed = ReadBlue(() => CardColors.GetColors(opt)),
            () => current = ReadBlue(() => CurrentCharacteristics.Colors(spell)));
        var before = without.ForGrowthBaseline("Reading the spell's printed color.");
        Assert.Equal(before, withLookup.AtMost(before, "Reading the spell's current color."));
        Assert.Equal(4096, printed);
        Assert.Equal(printed, current);

        static int ReadBlue(Func<IReadOnlySet<ManaColor>> read)
        {
            var matches = 0;
            for (var i = 0; i < 4096; i++)
                if (read().Contains(ManaColor.Blue)) matches++;
            return matches;
        }
    }

    [Fact]
    public async Task AnUnchangedPermanentSpellAddsNoEntryStampAllocation()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var vanguard = game.Place(game.Alice, "Elite Vanguard", ZoneType.Hand);
        var spell = await CannotBeCounteredGames.Cast(game, game.Alice, vanguard, "W", []);
        Action<Permanent, ObjectRef> earlier = static (_, _) => { };
        var reused = 0;
        AllocationMeasurement.MeasureBytes(() =>
        {
            reused = 0;
            for (var i = 0; i < 4096; i++)
                if (ReferenceEquals(SpellColorState.OnEntry(spell, earlier), earlier)) reused++;
        }).RequireClean();
        Assert.Equal(4096, reused);
    }
}
