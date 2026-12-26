using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Spells;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The "cast-from-hand" row: "You may cast a spell with mana value N or less from your hand without paying its mana cost."
/// (CR 118.9, 608.2g). The cells of the row, and what a free cast made as a spell resolves must keep to. The fixture instant
/// below has only the instruction; "Sram's Expertise" is the pool card the row finishes.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class CastFromHandSpellInAGameTests(ITestOutputHelper output)
{
    private const string F = "line." + InstructionSpellFamily.FamilyName;
    private const string CastFromHand = "cast-from-hand";
    private const string Sram = "Sram's Expertise";
    private const string Electrodominance = "Electrodominance";
    private const string Fixture = "Free Cast Fixture";

    private static BoardSpellGame Game() => (BoardSpellGame)SpellRowGame.For(CastFromHand);

    private Task Sweep(Variant variant) => new InstructionSpellProof().Sweep(
        CastFromHand, variant, (name, v) => Game().PlayCard(name, v), output);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = CastFromHand)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{CastFromHand};{Game().Words}"));

    [Theory]
    [InlineData("3", "X", "Centaur Courser:Hand:Alice")]
    [InlineData("X", "3", "Alice: Elite Vanguard,Grizzly Bears")]
    public async Task ChangingTheBoundFailsBecauseTheGameOffersDifferentCards(string originalBound, string changedBound,
        string changedOutcome)
    {
        static LineReading Reading(string bound) => new(InstructionSpellFamily.FamilyName,
            $"{CastFromHand};you may cast a spell with mana value {bound} or less from your hand without paying its mana cost");

        var proof = new InstructionSpellProof();
        var original = Reading(originalBound);
        await ProofRunner.For(proof).Baseline(original);

        using var scene = proof.NewScene();
        proof.Arrange(original, scene);
        var before = scene.Snapshot();
        await proof.Play(Reading(changedBound), scene);

        ((string)scene.Facts["seen"]!).Should().Contain(changedOutcome);
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => proof.Check(original, scene, before, scene.Snapshot()));
    }

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = CastFromHand)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = CastFromHand)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = CastFromHand)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = CastFromHand)]
    public Task Countered() => new InstructionSpellProof().Sweep(CastFromHand, Variant.Plain, Game().CounteredThenCastAgain, output);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = CastFromHand)]
    public Task RestInPeace() => new InstructionSpellProof().Sweep(CastFromHand, Variant.Plain,
        (name, v) => Game().Play(name, v, 2, restInPeace: true), output);

    [Fact]
    public void TheCastLineOfSramsExpertiseIsReadByTheRow()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Sram)!;
        var family = FamilyRegistry.LineFamily(InstructionSpellFamily.FamilyName);
        var line = PrintedLines.Of(card).Last(part => part.Number > 0);

        var reading = family.Read(card, line);

        reading.Should().NotBeNull();
        family.DefineSpell(reading!)!.Effect.Should().Be(new EffectDef.CastFromHandForFree(3));
    }

    // The draw paragraph's pair keeps its family: one owner for each line of each pool card.
    [Fact]
    public void RishkarsCastLineStaysWithItsOwnFamily()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Rishkar's Expertise")!;
        var row = FamilyRegistry.LineFamily(InstructionSpellFamily.FamilyName);

        PrintedLines.Of(card).Should().OnlyContain(line => row.Read(card, line) == null);
    }

    // An instant of only the instruction, with at most `maximum` as the bound.
    private static ICard FixtureIn(TestGame game, int maximum, TargetSpec[]? targets = null, params EffectDef[] before)
    {
        EffectDef effect = new EffectDef.CastFromHandForFree(maximum);
        if (before.Length > 0) effect = new EffectDef.Sequence(Seq.Of<EffectDef>([.. before, effect]));
        var definition = CardDefinition.Instant(Fixture, "{0}")
            .Spell(t => { foreach (var target in targets ?? []) t.Target(target); }, effect);
        return game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice), ZoneType.Hand);
    }

    // CR 608.2g: the timing of the free spell's type is ignored: a sorcery cast as an instant resolves, on another's turn.
    [Fact]
    public async Task ASorceryIsCastOnAnotherPlayersTurn()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var sorcery = game.Place(game.Alice, "Divination", ZoneType.Hand);
        foreach (var _ in Enumerable.Range(0, 2)) game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Script(game.Alice).QueueFromHand(sorcery);

        (await game.CastAsync(game.Alice, FixtureIn(game, 3))).Should().BeTrue();
        await game.ResolveAsync();

        sorcery.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(2, "Divination drew two");
    }

    // CR 107.3b, 202.3e: X is 0 for a free cast, and the mana value counts it so.
    [Fact]
    public async Task AnXSpellIsCastWithXZeroAndItsManaValueCountsItSo()
    {
        using var game = new TestGame();
        var ballista = game.Place(game.Alice, "Walking Ballista", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueFromHand(ballista);

        (await game.CastAsync(game.Alice, FixtureIn(game, 0))).Should().BeTrue();
        await game.ResolveAsync();

        casts.Last().Spell.ChosenX.Should().Be(0);
    }

    // CR 101.2, 601.3: a ban on a second spell this turn means no card is offered.
    [Fact]
    public async Task ABanOnCastingLeavesNothingToOffer()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Eidolon of Rhetoric");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(_ => throw new InvalidOperationException("Nothing may be offered."));

        (await game.CastAsync(game.Alice, FixtureIn(game, 3))).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Hand);
    }

    // The offer is judged again after the answer: a ban that came meanwhile still stops the cast.
    [Fact]
    public async Task TheChosenCardIsJudgedAgainAfterTheAnswer()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueFromHand(_ =>
        {
            game.Place(game.Bob, "Eidolon of Rhetoric");
            return bears;
        });

        (await game.CastAsync(game.Alice, FixtureIn(game, 3))).Should().BeTrue();
        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Hand);
        casts.Should().ContainSingle("only the fixture was cast");
    }

    // CR 118.9d: additional costs are still paid: a tax is paid, or the card is not offered.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATaxIsPaidOrTheSpellIsNotOffered(bool canPay)
    {
        using var game = new TestGame();
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var fixture = FixtureIn(game, 3);
        (await game.CastAsync(game.Alice, fixture)).Should().BeTrue();
        game.Place(game.Bob, "Thalia, Guardian of Thraben");
        var land = canPay ? (Permanent)game.Place(game.Alice, "Forest") : null;
        var asked = false;
        game.Script(game.Alice).QueueFromHand(candidates =>
        {
            asked = true;
            candidates.Should().ContainSingle().Which.Should().BeSameAs(shock);
            return shock;
        });
        game.Script(game.Alice).QueueTargets([game.Bob]);

        await game.ResolveAsync();

        asked.Should().Be(canPay);
        game.Bob.LifeTotal.Should().Be(canPay ? 18 : 20);
        if (land is not null) land.IsTapped.Should().BeTrue();
    }

    // CR 118.9d, 702.33a: kicker is an additional cost of the free cast and may be paid.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KickerMayBePaidOnTheFreeSpell(bool kick)
    {
        using var game = new TestGame();
        var verix = game.Place(game.Alice, "Verix Bladewing", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var fixture = FixtureIn(game, 4);
        (await game.CastAsync(game.Alice, fixture)).Should().BeTrue();
        if (kick) game.AddMana(game.Alice, "CCC");
        game.Script(game.Alice).QueueFromHand(verix);
        // With the kicker payable, the second way of the two is the kicked one.
        if (kick) game.Script(game.Alice).QueueMode(1);

        await game.ResolveAsync();

        ((Majik.Core.Spells.Spell)casts.Last().Spell).WasKicked.Should().Be(kick);
    }

    // CR 601.2c: a spell with no legal target is not offered.
    [Fact]
    public async Task ASpellWithNoLegalTargetIsNotOffered()
    {
        using var game = new TestGame();
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.Script(game.Alice).QueueFromHand(_ => throw new InvalidOperationException("Nothing may be offered."));

        (await game.CastAsync(game.Alice, FixtureIn(game, 3))).Should().BeTrue();
        await game.ResolveAsync();

        murder.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 709.3a, 716.3a: a half or an adventure is judged by its own mana value, not the card's.
    [Theory]
    [InlineData("Fire // Ice", 2, 2)]
    [InlineData("Wear // Tear", 1, 1)]
    [InlineData("Bonecrusher Giant", 2, 1)]
    public async Task EachWayOfACardIsJudgedByItsOwnManaValue(string name, int maximum, int ways)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Bob, "Mind Stone");
        game.Place(game.Bob, "Glorious Anthem");
        var offered = 0;
        game.Script(game.Alice).QueueFromHand(candidates =>
        {
            candidates.Should().Contain(card);
            offered = ResolvingCasts.Ways(card, game.Alice, EffectCast.WithoutPaying(maximum + 1),
                game.Context(), game.Services.Effects, out _).Count;
            return null;
        });

        (await game.CastAsync(game.Alice, FixtureIn(game, maximum))).Should().BeTrue();
        await game.ResolveAsync();

        offered.Should().Be(ways);
    }

    // CR 608.2c, 608.2b: the returned creature may be the card cast; with no target chosen the cast is still offered (115.6);
    // with every chosen target illegal the spell does not resolve.
    [Theory]
    [InlineData("returned")]
    [InlineData("no-target")]
    [InlineData("fizzles")]
    public async Task AfterATargetedInstruction(string how)
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", how == "returned" ? ZoneType.Battlefield : ZoneType.Hand);
        var target = new TargetPhraseFamily().Read(new Phrase("up to three target creatures"), Grammar.Engine.Start())!;
        var fixture = FixtureIn(game, 3, [target],
            new EffectDef.ReturnToOwnersHand(new Affected.Target(0, Distributive: true)));
        var victim = how == "fizzles" ? game.Place(game.Bob, "Grizzly Bears") : null;
        game.Script(game.Alice).QueueTargets(how == "returned" ? [bears] : victim is null ? [] : [victim]);
        var asked = false;
        game.Script(game.Alice).QueueFromHand(candidates =>
        {
            asked = true;
            candidates.Should().Contain(bears);
            return bears;
        });

        (await game.CastAsync(game.Alice, fixture)).Should().BeTrue();
        if (victim is not null)
        {
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(victim, ZoneType.Battlefield, ZoneType.Graveyard, game.Bob);
        }
        await game.ResolveAsync();

        asked.Should().Be(how != "fizzles");
        bears.Zone.Should().Be(how == "fizzles" ? ZoneType.Hand : ZoneType.Battlefield);
    }

    // CR 608.2g, 603.3: the free spell is put on the stack during the resolution and resolves after the first has finished;
    // a "whenever you cast" trigger goes above it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFreeSpellWaitsForTheFirstToFinish_AndItsCastTriggersGoAboveIt(bool announcedX)
    {
        using var game = new TestGame();
        var shock = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var first = announcedX ? game.Place(game.Alice, Electrodominance, ZoneType.Hand) : FixtureIn(game, 3);
        game.Place(game.Alice, "Young Pyromancer");
        game.Script(game.Alice).QueueFromHand(shock);
        if (announcedX)
        {
            game.AddMana(game.Alice, "RRCC");
            game.Script(game.Alice).QueueX(2);
            game.Script(game.Alice).QueueTargets([game.Bob]);
        }
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var order = new List<string>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Graveyard && e.Card is Card moved) order.Add($"{moved.Name} to graveyard");
            if (e.ToZone == ZoneType.Battlefield && e.Card is Permanent) order.Add("token");
        });

        (await game.CastAsync(game.Alice, first)).Should().BeTrue();
        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(announcedX ? 16 : 18);
        // Both spells trigger Pyromancer. The second token appears after the original spell finishes.
        order.Should().Equal("token", $"{first.Name} to graveyard", "token", "Shock to graveyard");
    }

    // Declining does nothing, and a hand with nothing to cast is asked no question.
    [Fact]
    public async Task DecliningOrHavingNothingDoesNothing()
    {
        using var game = new TestGame();
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).QueueFromHand((Card?)null);
        (await game.CastAsync(game.Alice, FixtureIn(game, 3))).Should().BeTrue();
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Hand);
        casts.Should().ContainSingle();

        game.Script(game.Alice).QueueFromHand(_ => throw new InvalidOperationException("No question."));
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(bears, ZoneType.Hand, ZoneType.Graveyard, game.Alice);
        (await game.CastAsync(game.Alice, FixtureIn(game, 3))).Should().BeTrue();
        await game.ResolveAsync();
    }

    // Saved while the question is open and replayed, the same card is offered and the same answer gives the same game.
    [Theory]
    [InlineData(2, Sram)]
    [InlineData(4, Sram)]
    [InlineData(2, Electrodominance)]
    [InlineData(4, Electrodominance)]
    public async Task ASaveWhileTheQuestionIsOpenReplays(int seats, string name)
    {
        LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(352995445));
            return HandCastTable(seats, name, "Grizzly Bears");
        }

        var table = Position();
        table.KeepOpeningHands = true;
        using var game = table.Facade;
        GameSnapshot? saved = null;
        PromptDto? open = null;
        string? after = null;
        table.Observe = prompt =>
        {
            if (saved is not null) after ??= Board(game);
            if (saved is null && prompt.Label?.Contains("hand", StringComparison.OrdinalIgnoreCase) == true
                && prompt.ExpectedKinds.Contains(nameof(ChoiceCommand)))
            {
                open = prompt;
                saved = game.SaveSnapshot();
            }
        };
        table.ChoiceAnswer = prompt => ReferenceEquals(prompt, open) ? Take(prompt) : null;
        var cast = false;
        await table.RunAsync(prompt =>
        {
            if (cast || !prompt.ExpectedKinds.Contains(nameof(CastSpellCommand))) return null;
            var spell = table.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == name);
            if (spell is null) return null;
            cast = true;
            return LiveTable.Cast(spell, HandCastX(name));
        });
        table.Problems.Should().BeEmpty();
        open.Should().NotBeNull();

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(offer => prompts.Writer.TryWrite(offer))).WaitAsync(HangGuard.Bound);
        var again = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) again = later;
        again.Label.Should().Be(open!.Label);
        again.ChoiceOptions!.Select(o => o.Label).Should().Equal(open.ChoiceOptions!.Select(o => o.Label));

        await replay.SubmitAsync(Take(again) with { PlayerId = again.PlayerId });
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        after.Should().Contain("Grizzly Bears:Stack", "the free spell waits on the stack");
        Board(replay).Should().Be(after);

        static ChoiceCommand Take(PromptDto prompt) =>
            new(prompt.ChoiceView!.Kind, [prompt.ChoiceOptions!.Single(option => option.Label == "Grizzly Bears").Id]);
        static string Board(GameFacade facade) => string.Join(" ", facade.LiveStack.GetAll().OfType<Majik.Core.Spells.Spell>().Select(s => s.Card)
            .Concat(facade.Seats.SelectMany(seat => seat.Zones.Battlefield.GetCards().Concat(seat.Zones.Hand.GetCards())
                .Concat(seat.Zones.Graveyard.GetCards()))).Select(card => $"{card.Name}:{card.Zone}"));
    }

    // CR 400.2: the hand is hidden. What the other seats and a spectator are sent is the same whether a card could have been cast
    // and was declined, or none could.
    [Theory]
    [InlineData(2, Sram)]
    [InlineData(4, Sram)]
    [InlineData(2, Electrodominance)]
    [InlineData(4, Electrodominance)]
    public async Task TheOthersAreNotToldWhetherACardCouldBeCast(int seats, string name)
    {
        async Task<List<string>> SentWhileHolding(string held, bool offered)
        {
            var table = HandCastTable(seats, name, held);
            table.KeepOpeningHands = true;
            using var game = table.Facade;
            var others = game.Seats.Where(seat => seat.Id != game.Alice.Id).ToList();
            var sent = new List<string>();
            var (cast, listening, asked) = (false, false, false);
            void Send(object message)
            {
                if (!listening) return;
                var json = JsonSerializer.Serialize(message);
                json.Should().NotContain(held);
                lock (sent) sent.Add(Varying().Replace(json, "#"));
            }

            using var events = game.SubscribeEnvelopes(envelope =>
            {
                foreach (var other in others) Send(envelope.PerPlayer is { } own ? own[other.Id] : envelope.Public);
                Send(envelope.Spectator ?? envelope.Public);
            });
            using var prompts = game.SubscribePrompts(prompt =>
            {
                if (prompt.PlayerId != game.Alice.Id) Send(prompt);
            });
            table.ChoiceAnswer = prompt =>
            {
                if (!listening || prompt.PlayerId != game.Alice.Id) return null;
                asked = true;
                return new ChoiceCommand(prompt.ChoiceView!.Kind, []);
            };
            await table.RunAsync(prompt =>
            {
                if (cast && table.StackCount == 0) listening = false;
                if (cast || !prompt.ExpectedKinds.Contains(nameof(CastSpellCommand))) return null;
                var spell = table.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == name);
                if (spell is null) return null;
                cast = listening = true;
                return LiveTable.Cast(spell, HandCastX(name));
            });
            table.Problems.Should().BeEmpty();
            asked.Should().Be(offered);
            return sent;
        }

        var declined = await SentWhileHolding("Grizzly Bears", offered: true);
        declined.Should().NotBeEmpty();
        (await SentWhileHolding("Hill Giant", offered: false)).Should().Equal(declined);
    }

    private static LiveTable HandCastTable(int seats, string name, string held)
    {
        var lands = HandCastX(name) is null ? Enumerable.Repeat("Plains", 4) : Enumerable.Repeat("Mountain", 5);
        var you = new Seat(Hand: [name, held], Battlefield: [.. lands]);
        var table = seats == 2 ? LiveTable.Create(you, new Seat()) : LiveTable.Create(you, new Seat(), new Seat(), new Seat());
        table.PreferTargets.Add(table.Bob.Id);
        return table;
    }

    private static int? HandCastX(string name) => name == Electrodominance ? 3 : null;

    // Ids and times differ from game to game.
    [GeneratedRegex("[0-9a-f]{8}-[0-9a-f-]{27}|\"(At|Seq|Sequence|Timestamp|Version)\":[^,}]*", RegexOptions.IgnoreCase)]
    private static partial Regex Varying();
}
