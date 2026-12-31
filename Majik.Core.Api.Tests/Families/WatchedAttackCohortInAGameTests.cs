using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("Individual attacks at two and four seats separate printed qualifications from all possible defenders.")]
[Trait("Category", "Guard")]
public sealed partial class WatchedAttackCohortInAGameTests
{
    [Theory]
    [InlineData("Barbed Foliage")]
    [InlineData("Briar Patch")]
    [InlineData("Calculating Lich")]
    [InlineData("Curse of the Forsaken")]
    [InlineData("Curse of Predation")]
    [InlineData("Dreadhorde Invasion")]
    [InlineData("Gahiji, Honored One")]
    [InlineData("Genestealer Locus")]
    [InlineData("Glory Bearers")]
    [InlineData("Gravity Well")]
    [InlineData("Isperia, Supreme Judge")]
    [InlineData("Keleth, Sunmane Familiar")]
    [InlineData("Kragma Warcaller")]
    [InlineData("Leeching Sliver")]
    [InlineData("Linden, the Steadfast Queen")]
    [InlineData("MacCready, Lamplight Mayor")]
    [InlineData("Marchesa's Decree")]
    [InlineData("Master Symmetrist")]
    [InlineData("Miriam, Herd Whisperer")]
    [InlineData("Ognis, the Dragon's Lash")]
    [InlineData("Raid Bombardment")]
    [InlineData("Reyav, Master Smith")]
    [InlineData("Sanctum Seeker")]
    [InlineData("Search the Premises")]
    [InlineData("Skyboon Evangelist")]
    [InlineData("Slaughter Singer")]
    [InlineData("Slumbering Dragon")]
    [InlineData("Spiritual Asylum")]
    [InlineData("Stonebrow, Krosan Hero")]
    [InlineData("Stonehoof Chieftain")]
    [InlineData("Tenured Inkcaster")]
    [InlineData("Thantis, the Warweaver")]
    [InlineData("Windreader Sphinx")]
    public async Task PrintedQualifiersAndRecipientsAtTwoAndFourSeats(string card)
    {
        var lines = new TriggeredLineFamily().LinesOf(card);
        var watched = lines.Where(line => TriggeredLineFamily.Frame(line.Reading)?.When is TriggerDef.ObjectAttacks).ToArray();
        Assert.NotEmpty(watched);
        foreach (var line in watched)
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            TriggeredLineProofTests.IsolatePrintedTrigger(game, line, lines);
            await WatchedAttackPrintedGame.Play(game, (Permanent)game.Place(game.Alice, card),
                TriggeredLineProof.Line(line.Reading));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Curse of Predation", 1)]
    [Validates("Curse of the Forsaken", 1)]
    public async Task CursesCanEnchantAnOpponentAndKeepTheirDifferentRecipients(int seats)
    {
        using var game = Seats(seats);
        var defender = game.Players[^1];
        var predation = (Permanent)game.Place(game.Alice, "Curse of Predation", ZoneType.Hand);
        var forsaken = (Permanent)game.Place(game.Alice, "Curse of the Forsaken", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "GGGWWW");
        game.Script(game.Alice).QueueTargets([defender]);
        Assert.True(await game.CastAsync(game.Alice, predation), CastRefusals(game));
        await game.ResolveAsync();
        game.Script(game.Alice).QueueTargets([defender]);
        Assert.True(await game.CastAsync(game.Alice, forsaken), CastRefusals(game));
        await game.ResolveAsync();
        Assert.Same(defender, predation.Enchanted);
        Assert.Same(defender, forsaken.Enchanted);

        var actor = seats == 4 ? game.Carol : game.Alice;
        var attacker = Bear(game, actor);
        var neighbour = Bear(game, actor);
        var walker = game.Place(defender, (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), defender));
        var life = actor.LifeTotal;
        await Declare(game, actor, (attacker, defender), (neighbour, walker));
        await game.ResolveAsync();

        Assert.Equal(life + 1, actor.LifeTotal);
        Assert.Equal(1, attacker.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, neighbour.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Kragma Warcaller", 1)]
    [Validates("Miriam, Herd Whisperer", 1)]
    public async Task HasteAndHexproofUseThePrintedCreatureTypesAndTurn(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        game.Place(you, "Kragma Warcaller");
        game.Place(you, "Miriam, Herd Whisperer");
        var minotaur = (Permanent)game.Place(you, "Hurloon Minotaur");
        var bear = Bear(game, you);
        var mount = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Mount).Place(game, you);
        var vehicle = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Vehicle).Place(game, you);
        var opposingMount = new WatchedCreatureFixtures.Creature(Type: CardSubtype.Mount).Place(game, opponent);
        game.SetTurn(you);

        Assert.True(minotaur.HasEffectiveKeyword("Haste"));
        Assert.False(bear.HasEffectiveKeyword("Haste"));
        Assert.True(mount.HasEffectiveKeyword("Hexproof"));
        Assert.True(vehicle.HasEffectiveKeyword("Hexproof"));
        Assert.False(bear.HasEffectiveKeyword("Hexproof"));
        Assert.False(opposingMount.HasEffectiveKeyword("Hexproof"));
        game.SetTurn(opponent);
        Assert.False(mount.HasEffectiveKeyword("Hexproof"));
        Assert.False(vehicle.HasEffectiveKeyword("Hexproof"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Marchesa's Decree", 1)]
    [Validates("Tenured Inkcaster", 1)]
    public async Task EntryEffectsLeaveTheMonarchAndTheChosenCreatureInPlace(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var witness = Bear(game, you);
        var untouched = Bear(game, opponent);
        var decree = (Permanent)game.Place(you, "Marchesa's Decree", ZoneType.Hand);
        var inkcaster = (Permanent)game.Place(you, "Tenured Inkcaster", ZoneType.Hand);
        game.Script(you).QueueTargets([witness]);
        await Enter(game, you, decree);
        await Enter(game, you, inkcaster);

        Assert.Same(you, game.Game.Monarch);
        Assert.Equal(1, witness.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, untouched.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Spiritual Asylum", 1)]
    [Validates("Spiritual Asylum", 2)]
    public async Task SpiritualAsylumStopsGivingShroudWhenTheAttackerMakesItLeave(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var source = (Permanent)game.Place(you, "Spiritual Asylum");
        var creature = Bear(game, you);
        var land = (Permanent)game.Place(you, "Forest");
        var opposingLand = (Permanent)game.Place(opponent, "Forest");
        Assert.True(creature.HasEffectiveKeyword("Shroud"));
        Assert.True(land.HasEffectiveKeyword("Shroud"));
        Assert.False(opposingLand.HasEffectiveKeyword("Shroud"));

        await Declare(game, you, (creature, opponent));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.False(creature.HasEffectiveKeyword("Shroud"));
        Assert.False(land.HasEffectiveKeyword("Shroud"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Slumbering Dragon", 2)]
    public async Task TheFifthCounterLetsTheDragonAttackAndBlock(int seats)
    {
        using var game = Seats(seats);
        var dragon = (Permanent)game.Place(game.Alice, "Slumbering Dragon");
        var enemy = Bear(game, game.Players[^1]);
        dragon.ClearSummoningSickness();
        dragon.Counters.Add(CounterType.PlusOnePlusOne, 4);
        Assert.False(BlockLegality.CanAttack(dragon, out _));
        Assert.False(BlockLegality.CanBlock(dragon, enemy, out _));

        await Declare(game, game.Players[^1], (enemy, game.Alice));
        await game.ResolveAsync();

        Assert.Equal(5, dragon.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(BlockLegality.CanAttack(dragon, out _));
        Assert.True(BlockLegality.CanBlock(dragon, enemy, out _));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Thantis, the Warweaver", 2)]
    public async Task ThantisRequiresAllEligibleCreaturesToAttack(int seats)
    {
        using var game = Seats(seats);
        var actor = game.Bob;
        game.Place(game.Alice, "Thantis, the Warweaver");
        var bear = Bear(game, actor);
        var other = Bear(game, actor);
        var declared = game.Record<CreatureAttacksEvent>();
        var otherDefender = seats == 4 ? game.Players[^1] : game.Alice;
        var planned = new CombatPlan([new(bear, game.Alice), new(other, otherDefender)]);
        game.Script(actor).QueueAttackers(_ =>
        {
            var request = AttackEachCombatInAGameTests.Request(game, actor);
            Assert.NotNull(request.Check(CombatPlan.None));
            Assert.NotNull(request.Check(new CombatPlan([new(bear, game.Alice)])));
            Assert.Null(request.Check(planned));
            return planned;
        });

        await game.RunTurnAsync(actor);

        Assert.Equal(2, declared.Count);
        Assert.Contains(declared, attack => attack.Attacker == bear);
        Assert.Contains(declared, attack => attack.Attacker == other);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [Validates("Titans' Vanguard", 2)]
    public async Task VanguardCountersResolveOnACastEvenIfTheSpellIsCountered(int seats, bool counter)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var colorless = (Permanent)game.Place(you, "Memnite");
        var colored = Bear(game, you);
        var theirs = (Permanent)game.Place(foe, "Memnite");
        var source = (Permanent)game.Place(you, "Titans' Vanguard", ZoneType.Hand);
        var placements = game.Record<CounterAddedEvent>();
        game.SetTurn(you);
        game.AddMana(you, "3RG");
        Assert.True(await game.CastAsync(you, source), CastRefusals(game));
        Assert.Equal(0, colorless.Counters.Count(CounterType.PlusOnePlusOne));
        if (counter)
        {
            var spell = Assert.Single(game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>());
            Assert.True(OracleSpellBinder.CounterSpell(game.Services.Stack, spell));
        }

        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, Assert.Single(placements).Target.Zone);
        Assert.Equal(1, colorless.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, colored.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, theirs.Counters.Count(CounterType.PlusOnePlusOne));
        if (counter)
        {
            Assert.Equal(ZoneType.Graveyard, source.Zone);
            return;
        }

        await Declare(game, you, (source, foe));
        await game.ResolveAsync();
        Assert.Equal(2, colorless.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, colored.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, theirs.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TemporaryChangesAffectBlockLegalityAndEndInCleanup(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(you, "Gravity Well");
        game.Place(you, "MacCready, Lamplight Mayor");
        game.Place(foe, "Barbed Foliage");
        var hawk = new WatchedCreatureFixtures.Creature(Power: 1, Keyword: "Flying").Place(game, you);
        var flank = new WatchedCreatureFixtures.Creature(Power: 3, Toughness: 4, Keyword: "Flanking").Place(game, you);
        var bear = new WatchedCreatureFixtures.Creature(Power: 2, Toughness: 4).Place(game, foe);
        var griffin = new WatchedCreatureFixtures.Creature(Power: 1, Keyword: "Flying").Place(game, foe);
        Assert.False(BlockLegality.CanBlock(bear, hawk, out _));

        game.Script(you).QueueAttackers(new CombatPlan([new(hawk, foe), new(flank, foe)]));
        game.Script(foe).QueueBlockers(new BlockPlan([new(griffin, hawk), new(bear, flank)]));
        var checkedInCombat = false;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, context =>
        {
            Assert.False(hawk.HasEffectiveKeyword("Flying"));
            Assert.True(hawk.HasEffectiveKeyword("Skulk"));
            Assert.False(BlockLegality.CanBlock(bear, hawk, out _));
            Assert.False(flank.HasEffectiveKeyword("Flanking"));
            Assert.Equal(4, bear.GetEffectiveToughness());
            checkedInCombat = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(checkedInCombat);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.True(hawk.HasEffectiveKeyword("Flying"));
        Assert.False(hawk.HasEffectiveKeyword("Skulk"));
        Assert.True(flank.HasEffectiveKeyword("Flanking"));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [Validates("Byrke, Long Ear of the Law", 3)]
    public async Task ByrkeDoublesCountersOnTheCreatureThatAlreadyHasThem(int seats, bool replacement)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(you, "Byrke, Long Ear of the Law");
        var matching = Bear(game, you);
        var other = Bear(game, you);
        matching.Counters.Add(CounterType.PlusOnePlusOne, 3);
        matching.Counters.Add(CounterType.Charge, 1);
        if (replacement) game.Place(you, "Doubling Season");

        await Declare(game, you, (matching, foe), (other, game.Bob));
        await game.ResolveAsync();

        Assert.Equal(replacement ? 9 : 6, matching.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, matching.Counters.Count(CounterType.Charge));
        Assert.Equal(0, other.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Keleth, Sunmane Familiar", 1)]
    public async Task KelethUsesTheCurrentControllerRatherThanTheCommandersOwner(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var keleth = (Permanent)game.Place(you, "Keleth, Sunmane Familiar");
        var partner = (Permanent)game.Place(you, "Rograkh, Son of Rohgahh");
        var stolen = (Permanent)game.Place(foe, "Isamaru, Hound of Konda");
        var other = (Permanent)game.Place(you, "Yoshimaru, Ever Faithful");
        game.Game.Commanders.Designate(keleth, you, null);
        game.Game.Commanders.Designate(partner, you, null);
        game.Game.Commanders.Designate(stolen, foe, null);
        stolen.ChangeController(you);

        await Declare(game, you, (keleth, foe), (partner, game.Bob), (stolen, foe), (other, game.Bob));
        await game.ResolveAsync();

        Assert.Equal(1, keleth.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, partner.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, stolen.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, other.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData("Isperia, Supreme Judge")]
    [InlineData("Windreader Sphinx")]
    [Validates("Isperia, Supreme Judge", 2)]
    [Validates("Windreader Sphinx", 2)]
    public async Task EachQualifyingAttackerOffersItsOwnDraw(string card)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = Seats(seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var source = game.Place(you, card);
            var walker = game.Place(you, (Permanent)DefinitionBuild.Build(
                CardDefinition.Planeswalker("Fixture Walker", "", 8).Build(), you));
            var bird = new WatchedCreatureFixtures.Creature(Keyword: "Flying");
            var first = bird.Place(game, foe);
            var second = bird.Place(game, foe);
            game.Script(you).QueueYesNo(false);
            game.Script(you).QueueYesNo(true);
            var before = you.Zones.Hand.CardsView.Count;

            await Declare(game, foe, (first, you), (second, walker));
            Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count(ability => ability.Source == source));
            await game.ResolveAsync();

            Assert.Equal(before + 1, you.Zones.Hand.CardsView.Count);
        }
    }

    // A word without a neighbour that just misses would let a wrong reading of it pass every game above.
    [Fact]
    public async Task EveryAttackerTheReaderAcceptsIsPlayedBesideANeighbourThatMisses()
    {
        var heads = AbilityCatalog.Pool().SelectMany(PrintedLines.Of).Select(line => AttackHead().Match(line.RecordText).Value)
            .Where(head => head.Length > 0).Distinct().Order(StringComparer.Ordinal)
            .Where(head => TriggerProductGame.TryFrame(head, "you gain 1 life")?.When is TriggerDef.ObjectAttacks { Host: null } when
                && when.What != ObjectFilter.Is(CardType.Creature)).ToArray();
        Assert.NotEmpty(heads);
        // The first card with this one also needs a board on which a creature entered in the turn of the attack.
        const string enteredThisTurn = "Whenever a creature you control that entered this turn attacks";
        Assert.Equal([enteredThisTurn], heads.Where(head => WatchedCreatureFixtures.For(head).All(witness => witness.Fits)));
        foreach (var head in heads.Where(head => head != enteredThisTurn))
        {
            using var game = Seats(4);
            var source = new WatchedCreatureFixtures.Creature().Place(game, game.Alice, TriggerProductGame.Frame(head, "you gain 1 life"));
            await WatchedAttackPrintedGame.Play(game, source, $"{head}, you gain 1 life.");
        }
    }

    [GeneratedRegex(@"\bWhen(?:ever)? (?:a|an|another) [^,.]*? attacks\b[^,.]*", RegexOptions.CultureInvariant)]
    private static partial Regex AttackHead();

    internal static TestGame Seats(int seats)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Forest", 20)]);
        return new TestGame(Seat(), Seat(), seats >= 3 ? Seat() : null,
            dave: seats == 4 ? Seat() : null, seed: 7543);
    }

    internal static string CastRefusals(TestGame game) => string.Join("; ", game.Script(game.Alice).ActionsReversed);

    internal static Permanent Bear(TestGame game, Player owner) => (Permanent)game.Place(owner, "Grizzly Bears");

    internal static async Task Enter(TestGame game, Player controller, Permanent card)
    {
        await game.Services.Zones.MoveCardAsync(card, ZoneType.Hand, ZoneType.Battlefield,
            new ResolutionContext(controller, null, game.Context(controller), []), controller);
        await game.ResolveAsync();
    }

    internal static async Task Declare(TestGame game, Player actor, params (Permanent Attacker, object Defender)[] attacks)
    {
        game.SetTurn(actor, StepStateType.DeclareAttackers);
        await DefendingPlayerDamageInAGameTests.Declare(game, actor, attacks);
        await DefendingPlayerDamageInAGameTests.Announce(game, actor);
    }
}
