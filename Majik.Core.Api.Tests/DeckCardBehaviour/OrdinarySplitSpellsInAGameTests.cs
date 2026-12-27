using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("Two ordered spell definitions and the printed line numbers of each released split card.")]
public sealed partial class OrdinarySplitSpellsInAGameTests
{
    internal const string Collision = "Collision // Colossus";
    internal const string Expansion = "Expansion // Explosion";
    internal const string Integrity = "Integrity // Intervention";
    internal const string Repudiate = "Repudiate // Replicate";
    private const string Tax = "Thalia, Guardian of Thraben";

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(Collision, "Collision", "Colossus")]
    [InlineData(Expansion, "Expansion", "Explosion")]
    [InlineData(Integrity, "Integrity", "Intervention")]
    [InlineData(Repudiate, "Repudiate", "Replicate")]
    public void BothPrintedFacesGenerateOneDefinition(string name, string left, string right)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.Generate(row);
        Assert.Empty(result.Refusals);
        var written = Assert.IsType<GeneratedCard>(result.Card);
        Assert.Equal(Layout.Split, written.Definition.Layout);
        Assert.Equal(new[] { left, right }, written.Definition.Faces.Select(face => face.Printed.Name));
        Assert.All(written.Definition.Faces, face => Assert.NotNull(face.Spell));
        Assert.Equal(PrintedLines.Of(row).Skip(1).Select(line => line.Number), written.Lines.Select(line => line.Line));
        Assert.Contains("CardDefinition.Split", DefinitionSource.Write(written));
    }

    [Theory]
    [InlineData("Wear // Tear")]
    [InlineData("Commit // Memory")]
    [InlineData("Bottomless Pool // Locker Room")]
    [InlineData("Breaking // Entering")]
    [InlineData("Dead // Gone")]
    public void UnsupportedWaysDoNotProduceAPairedDefinition(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        Assert.Null(DefinitionGenerator.Generate(row).Card);
    }

    [Fact]
    public void AReadableHalfAndAnUnreadHalfCannotGenerate()
    {
        var example = EmbeddedCardRepository.Shared.GetByName(Collision)!;
        var pair = new CardEntity
        {
            Name = "Collision // Unclear",
            Layout = "split",
            TypeLine = "Instant // Instant",
            Faces = [example.Faces[0], new("Unclear", "{U}", "Instant", "Target spell does something else.")],
        };

        var result = DefinitionGenerator.Generate(pair);

        Assert.Null(result.Card);
        Assert.Contains(result.Refusals, reason => reason.Contains("line 2 (Unclear)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CollisionAndColossusPayTheTaxAndResolveOnlyTheChosenHalf(int seats, bool right)
    {
        const string flyer = "Wind Drake";
        const string bear = "Grizzly Bears";
        var table = Table(seats, new Seat(Hand: [Collision], Battlefield: ["Forest", "Forest", "Mountain", bear]),
            new Seat(Battlefield: [flyer, Tax]));
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, Collision);
        var creature = Assert.IsAssignableFrom<Permanent>(table.In(table.Alice, ZoneType.Battlefield, bear));
        var flying = table.In(table.Bob, ZoneType.Battlefield, flyer);
        table.PreferTargets.Add(right ? creature.InstanceId : flying.InstanceId);
        var casts = new List<(string Name, int Value, int Payment, ManaColor[] Colors)>();
        var moves = new List<ZoneType>();
        game.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell is Spell spell && ReferenceEquals(spell.Card, card))
                casts.Add((card.Name, SpellManaValue.Of(spell), spell.ManaSpent.Total, CardColors.GetColors(card).ToArray()));
        });
        game.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (ReferenceEquals(e.Card, card)) moves.Add(e.ToZone);
        });
        var sawPump = false;
        table.Observe = _ =>
        {
            if (card.Zone != ZoneType.Graveyard || creature.GetEffectivePower() != 6) return;
            Assert.Equal(4, creature.GetEffectiveToughness());
            Assert.True(CombatAbilities.HasTrample(creature));
            sawPump = true;
        };
        var cast = false;

        await table.RunAsync(p => Offer(p, card, right ? "split-right" : "split-left", ref cast));

        Assert.Empty(table.Problems);
        Assert.True(cast);
        var receipt = Assert.Single(casts);
        Assert.Equal(right ? "Colossus" : "Collision", receipt.Name);
        Assert.Equal(2, receipt.Value);
        Assert.Equal(3, receipt.Payment);
        Assert.Equal(new[] { ManaColor.Red, ManaColor.Green }.Order(), receipt.Colors.Order());
        Assert.Equal(right, sawPump);
        Assert.Equal(right ? ZoneType.Battlefield : ZoneType.Graveyard, flying.Zone);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Equal(Collision, card.Name);
        Assert.Equal(new[] { "Collision", "Colossus" }, CardNames.Of(card));
        Assert.Equal(4, Assert.IsAssignableFrom<Majik.Core.Cards.Card>(card).ManaCostValue.TotalValue);
        Assert.Equal(1, moves.Count(zone => zone == ZoneType.Graveyard));
        Assert.Same(card, Assert.Single(table.Alice.Zones.Graveyard.GetCards(), c => c.InstanceId == card.InstanceId));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task ExplosionUsesTheSameAnnouncedXForDamageAndAnotherPlayersDraw(int seats) =>
        PlayDamageAndDraw(Expansion, "Explosion", seats);

    internal static async Task PlayDamageAndDraw(string name, string half, int seats)
    {
        Majik.Core.Api.Tests.NodePilot.Table.Count();
        var table = Table(seats, new Seat(Hand: [name],
            Battlefield: ["Island", "Island", "Island", "Mountain", "Mountain", "Mountain", "Mountain"]),
            new Seat(Battlefield: [Tax]));
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, name);
        var drawer = seats == 4 ? table.Carol : table.Bob;
        table.TargetOrder.Enqueue(table.Bob.Id);
        table.TargetOrder.Enqueue(drawer.Id);
        table.XAnswer = 2;
        var casts = new List<(string Name, int ManaValue, int Paid)>();
        var results = new List<(string Action, Guid Player)>();
        var startingLife = table.Bob.LifeTotal;
        game.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (e.Spell is Spell spell && ReferenceEquals(spell.Card, card))
                casts.Add((card.Name, SpellManaValue.Of(spell), spell.ManaSpent.Total));
        });
        var cast = false;
        game.EventBus.Subscribe<DamageDealtEvent>(e =>
        {
            if (ReferenceEquals(e.SourceCard, card)) results.Add(("damage", e.TargetInstanceId));
        });
        game.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (game.LiveStack.CurrentlyResolving is Spell spell && ReferenceEquals(spell.Card, card))
                results.Add(("draw", e.Player.Id));
        });

        await table.RunAsync(p => Offer(p, card, "split-right", ref cast));

        Assert.Empty(table.Problems);
        Assert.Equal((half, 6, 7), Assert.Single(casts));
        Assert.Equal(new[] { ("damage", table.Bob.Id), ("draw", drawer.Id), ("draw", drawer.Id) }, results);
        Assert.Equal(startingLife - 2, table.Bob.LifeTotal);
        Assert.Equal(name, card.Name);
        Assert.Equal(6, Assert.IsAssignableFrom<Majik.Core.Cards.Card>(card).ManaCostValue.TotalValue);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ExpansionCopiesTheHalfManaValueFourAndRetargetsBothInstructions(int seats)
    {
        using var game = NewGame(seats);
        var alice = game.Alice;
        var bob = game.Bob;
        var drawer = seats == 4 ? game.Carol : alice;
        var pair = game.Place(bob, Expansion, ZoneType.Hand);
        var expansion = game.Place(alice, Expansion, ZoneType.Hand);
        game.Place(alice, "Young Pyromancer");
        game.Place(bob, "Sapphire Medallion");
        game.SetTurn(bob);
        var copied = game.Record<SpellCopiedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Script(bob).QueueX(4);
        var over = await CannotBeCounteredGames.Cast(game, bob, game.Place(bob, "Blaze", ZoneType.Hand), "4R", alice);
        game.Script(bob).QueueX(0);
        var right = new SplitCardCastCost(SplitCards.For(pair)!, fused: false);
        game.AddMana(bob, "UURR");
        game.Script(bob).QueueTargets([alice]);
        game.Script(bob).QueueTargets([bob]);
        Assert.True(await game.ActAsync(bob, new PriorityAction.CastSpell(pair, [], AlternativeCost: right)));
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(4, SpellManaValue.Of(original));
        Assert.Equal(6, pair.PrintedDefinition!.Faces.Sum(face => ManaCost.Parse(face.Printed.ManaCost).TotalValue));

        game.Script(alice).QueueTargets([original]);
        game.AddMana(alice, "UU");
        Assert.True(await game.CastAsync(alice, expansion));
        var targets = Assert.Single(game.Script(alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(original, targets);
        Assert.DoesNotContain(over, targets);
        game.Script(alice).QueueTargets([bob]);
        game.Script(alice).QueueTargets([drawer]);

        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copied).Spell);
        Assert.Equal(new[] { "Explosion" }, CardNames.Of(copy.Card));
        Assert.Equal(4, SpellManaValue.Of(copy));
        Assert.Equal(new object[] { bob, drawer }, copy.ChosenTargets);
        Assert.Equal(0, copy.ChosenX);
        Assert.Empty(draws);
        Assert.Equal(1, alice.Zones.Battlefield.GetCards().Count(card => card.Name == "Elemental Token"));
        Assert.Equal(16, alice.LifeTotal);
        Assert.Equal(Expansion, pair.Name);
        Assert.Equal(ZoneType.Graveyard, pair.Zone);
        Assert.Equal(ZoneType.Graveyard, expansion.Zone);
    }

    [Theory, InlineData(2), InlineData(4), SecondEffectCase]
    public async Task ExplosionCopyKeepsXWhenTheOriginalReturnsToHand(int seats)
    {
        using var game = NewGame(seats);
        var original = game.Place(game.Alice, Expansion, ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        var copies = game.Record<SpellCopiedEvent>();
        var drawer = seats == 4 ? game.Carol : game.Bob;
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2UURR");
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueTargets([game.Alice]);
        var right = new SplitCardCastCost(SplitCards.For(original)!, fused: false);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(original, [], AlternativeCost: right)));
        var waiting = Assert.IsType<Spell>(game.Services.Stack.Top);
        await ScenarioKit.Cast(game, game.Bob, "Narset's Reversal", "UU", waiting);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        game.Script(game.Bob).QueueTargets([drawer]);

        await game.ResolveAsync();

        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Equal(2, copy.ChosenX);
        Assert.Equal(new[] { "Explosion" }, CardNames.Of(copy.Card));
        Assert.Equal(new object[] { game.Alice, drawer }, copy.ChosenTargets);
        Assert.Equal(18, game.Alice.LifeTotal);
        Assert.Equal(new[] { drawer.Id, drawer.Id }, draws.Select(draw => draw.Player.Id));
        Assert.Equal(Expansion, original.Name);
        Assert.Equal(ZoneType.Hand, original.Zone);
        Assert.Same(original, Assert.Single(game.Alice.Zones.Hand.GetCards(), c => c.InstanceId == original.InstanceId));
    }

    [Theory, InlineData(2, false), InlineData(4, false), InlineData(2, true), InlineData(4, true)]
    public async Task IntegrityAndInterventionUseTheRedSpellReductionAndResolveTheirOwnClause(int seats, bool right)
    {
        using var game = NewGame(seats);
        var pair = game.Place(game.Alice, Integrity, ZoneType.Hand);
        var bear = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Grizzly Bears"));
        game.Place(game.Alice, "Ruby Medallion");
        game.Place(game.Bob, Tax);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, right ? "2RW" : "W");
        var spec = SplitCards.For(pair)!;
        if (right) game.Script(game.Alice).QueueTargets([game.Bob]);
        else game.Script(game.Alice).QueueTargets([bear]);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(pair, [],
            AlternativeCost: right ? new SplitCardCastCost(spec, fused: false) : null)));

        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(pair, spell.Card);
        Assert.Equal(right ? "Intervention" : "Integrity", pair.Name);
        Assert.Equal(right ? 4 : 1, SpellManaValue.Of(spell));
        Assert.Equal(right ? 4 : 1, spell.ManaSpent.Total);
        await game.ResolveAsync();

        Assert.Equal(right ? 2 : 4, bear.GetEffectivePower());
        Assert.Equal(right ? 2 : 4, bear.GetEffectiveToughness());
        Assert.Equal(right ? 17 : 20, game.Bob.LifeTotal);
        Assert.Equal(right ? 23 : 20, game.Alice.LifeTotal);
        Assert.Equal(Integrity, pair.Name);
        Assert.Equal(5, pair.ManaCostValue.TotalValue);
        Assert.Same(pair, Assert.Single(game.Alice.Zones.Graveyard.GetCards(), c => c.InstanceId == pair.InstanceId));
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task ACounterspellReadsIntegrityAsOneAndTheGraveyardGetsTheWholeCard(int seats)
    {
        using var game = NewGame(seats);
        var pair = game.Place(game.Alice, Integrity, ZoneType.Hand);
        var target = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Grizzly Bears"));
        var moves = game.Record<CardMovedEvent>();
        game.SetTurn(game.Alice);
        var half = await CannotBeCounteredGames.Cast(game, game.Alice, pair, "W", target);
        await ScenarioKit.Cast(game, game.Bob, "Minor Misstep", "U", half);
        await game.ResolveAsync();

        Assert.Equal(2, target.GetEffectivePower());
        Assert.Equal(Integrity, pair.Name);
        Assert.Equal(5, pair.ManaCostValue.TotalValue);
        Assert.Equal(ZoneType.Graveyard, pair.Zone);
        Assert.Single(moves, move => ReferenceEquals(move.Card, pair) && move.ToZone == ZoneType.Graveyard);

        await ScenarioKit.Cast(game, game.Alice, "Call to Mind", "2U", pair);
        await game.ResolveAsync();
        Assert.Same(pair, Assert.Single(game.Alice.Zones.Hand.GetCards(), card => card.InstanceId == pair.InstanceId));
        var right = new SplitCardCastCost(SplitCards.For(pair)!, fused: false);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.AddMana(game.Alice, "2RW");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(pair, [], AlternativeCost: right)));
        Assert.Equal("Intervention", pair.Name);
        await game.ResolveAsync();
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(23, game.Alice.LifeTotal);
        Assert.Equal(Integrity, pair.Name);
        Assert.Equal(2, moves.Count(move => ReferenceEquals(move.Card, pair) && move.ToZone == ZoneType.Graveyard));
    }

    [Theory, InlineData(2, false), InlineData(2, true), InlineData(4, false), InlineData(4, true)]
    public async Task RepudiateCountersOnlyTheChosenAbilityThroughTheTax(int seats, bool chooseTrigger)
    {
        using var game = NewGame(seats);
        var pair = game.Place(game.Alice, Repudiate, ZoneType.Hand);
        var foe = game.Players[^1];
        game.SetTurn(foe);
        game.Place(foe, Tax);
        var (_, triggered) = await CounterAbilityGame.Draw(game, foe);
        var dragon = Assert.IsAssignableFrom<Permanent>(game.Place(foe, CounterAbilityGame.PumpSource));
        var activated = await CounterAbilityGame.Pump(game, foe, dragon);
        var handBefore = foe.Zones.Hand.Count;
        var powerBefore = dragon.GetEffectivePower();
        game.AddMana(game.Alice, "1UG");

        Assert.True(await game.CastAsync(game.Alice, pair, chooseTrigger ? triggered : activated));
        Assert.Equal("Repudiate", pair.Name);
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal((2, 3), (SpellManaValue.Of(spell), spell.ManaSpent.Total));
        var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Equal(2, offered.Count);
        Assert.Contains(triggered, offered);
        Assert.Contains(activated, offered);

        await game.ResolveAsync();

        Assert.Equal(handBefore + (chooseTrigger ? 0 : 1), foe.Zones.Hand.Count);
        Assert.Equal(powerBefore + (chooseTrigger ? 1 : 0), dragon.GetEffectivePower());
        Assert.Equal(Repudiate, pair.Name);
        Assert.Same(pair, Assert.Single(game.Alice.Zones.Graveyard.GetCards(), card => card.InstanceId == pair.InstanceId));
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task ReplicateCopiesYourCreatureAndItsEntersAbilityThroughTheTax(int seats)
    {
        using var game = NewGame(seats);
        var pair = game.Place(game.Alice, Repudiate, ZoneType.Hand);
        const string creature = "Elvish Visionary";
        var original = game.Place(game.Alice, creature);
        game.Place(game.Bob, creature);
        game.Place(game.Bob, Tax);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2GU");
        game.Script(game.Alice).QueueTargets([original]);
        var right = new SplitCardCastCost(SplitCards.For(pair)!, fused: false);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(pair, [], AlternativeCost: right)));
        Assert.Equal("Replicate", pair.Name);
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal((3, 4), (SpellManaValue.Of(spell), spell.ManaSpent.Total));
        Assert.Same(original, Assert.Single(Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates));

        await game.ResolveAsync();

        var token = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), card => card.IsToken);
        Assert.Equal(creature, token.Name);
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
        Assert.Equal(Repudiate, pair.Name);
        Assert.Same(pair, Assert.Single(game.Alice.Zones.Graveyard.GetCards()));
    }

    [Fact]
    public async Task CancellingColossusDuringTargetChoiceLeavesCollisionAvailable()
    {
        var table = Table(4, new Seat(Hand: [Collision], Battlefield: ["Mountain", "Forest", "Grizzly Bears"]),
            new Seat(Battlefield: ["Wind Drake"]));
        using var facade = table.Facade;
        var pair = table.In(table.Alice, ZoneType.Hand, Collision);
        var flyer = table.In(table.Bob, ZoneType.Battlefield, "Wind Drake");
        table.PreferTargets.Add(flyer.InstanceId);
        var right = false;
        var left = false;
        var cancelled = false;
        Task? concession = null;
        table.CancelPrompt = p =>
        {
            if (!right || concession is not null || !p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return false;
            concession = facade.ConcedeAsync(facade.Seats[3].Id);
            return true;
        };
        table.CancelAt = p => right && !cancelled && p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) && (cancelled = true);
        var names = new List<string>();
        facade.EventBus.Subscribe<SpellCastEvent>(e =>
        {
            if (ReferenceEquals(e.Spell.Card, pair)) names.Add(pair.Name);
        });

        await table.RunAsync(p => cancelled ? Offer(p, pair, "split-left", ref left) : Offer(p, pair, "split-right", ref right));
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);

        Assert.Empty(table.Problems);
        Assert.Equal(new[] { "Collision" }, names);
        Assert.Equal(ZoneType.Graveyard, flyer.Zone);
        Assert.Equal(Collision, pair.Name);
        Assert.Equal(ZoneType.Graveyard, pair.Zone);
        Assert.True(facade.Seats[3].HasLost);
    }

    private static TestGame NewGame(int seats)
    {
        return Majik.Core.Api.Tests.NodePilot.Table.New(deck: ["Wastes", "Wastes", "Wastes", "Wastes"], atLeast: seats);
    }

    internal static LiveTable Table(int seats, Seat alice, Seat bob) =>
        seats == 4 ? LiveTable.Create(alice, bob, new Seat(), new Seat()) : LiveTable.Create(alice, bob);

    internal static GameCommand? Offer(PromptDto prompt, ICard card, string way, ref bool cast)
    {
        if (cast || prompt.LegalActions?.CastOptions?.Any(option => option.CardInstanceId == card.InstanceId && option.Id == way) != true)
            return null;
        cast = true;
        return new CastSpellCommand(card.InstanceId, [], null, null, way);
    }
}
