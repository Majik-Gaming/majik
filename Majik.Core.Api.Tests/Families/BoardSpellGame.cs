using System.Text.RegularExpressions;
using Majik.Core.CardText;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of a row whose instruction changes what is on the table. A row arranges a board for the instruction's words,
/// says what its spell may choose and what it must leave behind, worked out from the words and the printed cards and not from
/// the engine's reading, and the same board is played by the row's fixture spell (the family's proof) and by each pool card
/// (CR 608.2c): owned, another player's card, copied, countered and cast again, beside Rest in Peace and at four seats.
/// </summary>
internal abstract partial class BoardSpellGame : SpellRowGame
{
    private protected const string Fixture = "Instruction Fixture";
    internal const int X = 3;
    internal const string FixtureBoard = "fixture board";

    private protected virtual int FixtureX => X;

    /// <summary>The mana the fixture instant is paid with.</summary>
    private protected virtual string FixtureMana(string words) => new('C', FixtureX);

    internal sealed record TargetSlot(IReadOnlyList<object> Chosen, IReadOnlyList<object>? Named);

    /// <summary>One arrangement: what is chosen, what the spell may choose when it asks, and what is true afterwards.</summary>
    internal sealed record Board(Func<string> Observe, string Expected)
    {
        public IReadOnlyList<object> Chosen { get; init; } = [];
        public IReadOnlyList<object>? Named { get; init; }
        public IReadOnlyList<TargetSlot>? Slots { get; init; }
        /// <summary>Whether what the spell did shows before <see cref="Then"/> plays it: asked as a card is drawn.</summary>
        internal Func<bool>? AtDraw { get; init; }

        // CR 707.10c: the copy asks about each chosen target, including several from one request.
        internal int RetargetAnswers => Slots?.Sum(slot => slot.Chosen.Count) ?? Chosen.Count;

        internal void QueueTargets(ScriptedAgent agent, bool includeEmpty = false)
        {
            if (Slots is { } slots)
            {
                foreach (var slot in slots) agent.QueueTargets(slot.Chosen);
            }
            else if (includeEmpty || Chosen.Count > 0) agent.QueueTargets(Chosen);
        }

        internal Func<string>? ExpectedAfterPayment { get; init; }

        internal string ExpectedResult() => ExpectedAfterPayment?.Invoke() ?? Expected;

        /// <summary>Checks the instruction while the rest of the stack is still waiting to resolve.</summary>
        public Func<bool>? CheckAtResolution { get; init; }

        /// <summary>What is played once the spell has resolved, so that what it did can be seen.</summary>
        public Func<Task> Then { get; init; } = () => Task.CompletedTask;
    }

    /// <summary>The words of the instruction the family's proof plays.</summary>
    internal abstract string Words { get; }

    /// <summary>Whether the row's spell chooses an opponent of its controller.</summary>
    internal virtual bool TargetsAnOpponent(string words) => false;

    /// <summary>Whether the family's proof arranges the board before the spell is cast, so that a mutant plays on the
    /// board of the original. A row whose game needs that says so in its own class.</summary>
    internal virtual bool SharesItsBoardWithMutants => false;

    /// <param name="casters">Who controls each spell that resolves, the caster of the card first.</param>
    private protected abstract Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words);

    private protected virtual Board ArrangePrinted(TestGame game, IReadOnlyList<Player> casters, Player foe,
        CardEntity card, string words) => Arrange(game, casters, foe, words);

    // Mutants play on the original board and answer the original choices.
    internal virtual Board ArrangeFixture(Scene scene, string words) => Arrange(scene.Game, [scene.You], scene.Game.Bob, words);

    /// <summary>The row game of a paragraph a row reads and its board, for a card another class plays whole; null for any
    /// other paragraph.</summary>
    internal static Func<TestGame, IReadOnlyList<Player>, Player, Board>? Of(CardEntity row, string text)
    {
        var family = InstructionSpellInAGameTests.Family;
        if (family.Read(row, text) is not { } reading
            || SpellRowGame.For(InstructionSpellFamily.PartitionOf(reading)) is not BoardSpellGame game) return null;
        var words = reading.Parameters[(reading.Parameters.IndexOf(';') + 1)..];
        return (board, casters, foe) => game.Arrange(board, casters, foe, words);
    }

    /// <summary>The board of a row for the words of a paragraph another class plays whole.</summary>
    internal static Func<TestGame, IReadOnlyList<Player>, Player, Board> OfRow(string row, string words)
    {
        var game = (BoardSpellGame)SpellRowGame.For(row);
        return (board, casters, foe) => game.Arrange(board, casters, foe, words);
    }

    private protected static Card Put(TestGame game, Player player, string name)
    {
        var card = game.Place(player, name, ZoneType.Battlefield);
        if (card is Permanent permanent) permanent.ClearSummoningSickness();
        return card;
    }

    private protected static bool Is(Card card, string type) =>
        EmbeddedCardRepository.Shared.GetByName(card.Name)!.TypeLine.Contains(type, StringComparison.Ordinal);

    internal override async Task PlaySpell(SpellDef? spell, Scene scene)
    {
        var (game, you) = (scene.Game, scene.You);
        var original = scene.Facts.GetValueOrDefault(FixtureBoard) as Board;
        var words = (string?)scene.Facts.GetValueOrDefault("words") ?? Words;
        var board = original ?? ArrangeFixture(scene, words);
        var definition = CardDefinition.Instant(Fixture, "{X}");
        if (spell is not null)
            definition.Spell(targets => { foreach (var target in spell.Targets) targets.Target(target); }, spell.Effect);
        Card? sacrifice = null;
        if (words.Contains("the sacrificed creature's power", StringComparison.Ordinal))
        {
            var costs = CastCostRows.ReadRequired("sacrifice a creature");
            definition.WithAbility(new CastWayDef(costs));
            var payment = RequiredCastPaymentFixture.Supply(game, you, costs);
            payment.PreferReturnsAndSacrifices();
            sacrifice = payment.FirstSacrifice;
            ObjectAmountWitness.MeasurePayment(game, sacrifice);
        }
        if (words.Contains(CountedBoostWords.ExiledPower, StringComparison.Ordinal))
        {
            var costs = CastCostRows.ReadRequired("exile a creature card from your graveyard");
            definition.WithAbility(new CastWayDef(costs));
            RequiredCastPaymentFixture.Supply(game, you, costs);
        }
        var card = game.Place(you, DefinitionBuild.Build(definition.Build(), you), ZoneType.Hand);
        game.AddMana(you, FixtureMana(words));
        game.Script(you).QueueX(FixtureX);
        if (spell is { Targets.Count: > 0 }) board.QueueTargets(game.Script(you), includeEmpty: true);
        (await game.CastAsync(you, card)).Should().BeTrue("the fixture instant is cast");
        if (original is not null || board.Slots is not null) CheckTargets(game.Script(you), board, words, sacrifice);
        await game.ResolveAsync();
        await board.Then();
        scene.Facts["seen"] = board.Observe();
        scene.Facts["expected"] = board.ExpectedResult();
    }

    internal override void Check(Snapshot before, Snapshot after) =>
        throw new InvalidOperationException("A board game is checked against its scene.");

    internal void Check(Scene scene) => ((string)scene.Facts["seen"]!).Should().Be((string)scene.Facts["expected"]!);

    [GeneratedRegex(@"\bup to (one|two|three) (?:other )?target ")]
    private static partial Regex UpToTargets();

    private static void CheckTargets(ScriptedAgent agent, Board board, string words, Card? payment = null)
    {
        // CR 115.6, 601.2c: "up to N" may take none and no more than N.
        if (agent.TargetRequestsSeen is [var only] && UpToTargets().Match(words) is { Success: true } upTo)
            (only.MinTargets, only.MaxTargets).Should().Be((0, upTo.Groups[1].Value switch { "two" => 2, "three" => 3, _ => 1 }), words);
        if (board.Slots is { } slots)
        {
            agent.TargetRequestsSeen.Should().HaveCount(slots.Count);
            for (var i = 0; i < slots.Count; i++)
                if (slots[i].Named is { } candidates)
                    CheckTargets(agent.TargetRequestsSeen[i].LegalCandidates, candidates, words, payment);
        }
        else if (board.Named is { } named)
            CheckTargets(agent.TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates, named, words, payment);
    }

    private static void CheckTargets(IReadOnlyList<object> offered, IReadOnlyList<object> named, string words, Card? payment)
    {
        if (payment is not null) offered = offered.Where(candidate => candidate != payment).ToArray();
        // Compare object identity without traversing the referenced permanents.
        offered.Should().HaveCount(named.Count, $"these are what \"{words}\" names");
        named.Should().OnlyContain(choice => offered.Any(candidate => Majik.Core.Stack.StackEntry.SameTarget(candidate, choice)),
            $"\"{words}\" names them");
    }

    // The paragraphs of one spell: what each may choose in the order printed, and everything each leaves behind.
    private static Board Together(IReadOnlyList<Board> boards) => boards is [var one] ? one : new(
        () => string.Join(" | ", boards.Select(b => b.Observe())), string.Join(" | ", boards.Select(b => b.Expected)))
    {
        Chosen = [.. boards.SelectMany(b => b.Chosen)],
        Named = boards.Select(b => b.Named).FirstOrDefault(named => named is not null),
        ExpectedAfterPayment = () => string.Join(" | ", boards.Select(b => b.ExpectedResult())),
        Slots = boards.Any(board => board.Slots is not null)
            ? [.. boards.SelectMany(ExplicitSlots)]
            : null,
        Then = async () =>
        {
            foreach (var board in boards) await board.Then();
        },
    };

    private static IReadOnlyList<TargetSlot> ExplicitSlots(Board board) =>
        board.Slots ?? (board.Chosen.Count == 0 ? [] : [new(board.Chosen, board.Named)]);

    internal override Task PlayCard(string name, Variant variant, int seats = 2) => Play(name, variant, seats);

    internal virtual Task CounteredThenCastAgain(string name, Variant variant) => Play(name, Variant.Plain, 2, countered: true);

    internal async Task Play(string name, Variant variant, int seats, bool countered = false, bool restInPeace = false)
    {
        var family = InstructionSpellInAGameTests.Family;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var printed = family.LinesOf(name);
        if (SplitSpellPrinting.CanGenerateSpellPair(row))
        {
            foreach (var half in printed.GroupBy(line => line.Reading.Rest).Where(half =>
                half.Any(line => InstructionSpellFamily.PartitionOf(line.Reading) == Row)))
            {
                var face = FaceCast.Printing(row, PrintedLines.Of(row)[half.First().Line]);
                await Play(row, face, [.. half], variant, seats, countered, restInPeace);
            }
            return;
        }
        await Play(row, FaceCast.Front(row), printed, variant, seats, countered, restInPeace);
    }

    /// <summary>CR 702.40a: the copies may take new targets. These games are about the spell's own words, so they keep the
    /// original's.</summary>
    private protected static void KeepStormTargets(Majik.Core.Players.Agents.ScriptedAgent script, CardEntity row)
    {
        if (!PrintedLines.Of(row).Any(line => StormKeywordProofTests.ReadsStorm(row, line))) return;
        var otherTargets = script.OtherTargets;
        script.OtherTargets = request => request.CopyRetarget is not null ? []
            : otherTargets?.Invoke(request) ?? throw new InvalidOperationException("No target answer was queued.");
    }

    private static async Task Play(CardEntity row, FaceCast face, IReadOnlyList<FoundLine> printed,
        Variant variant, int seats, bool countered, bool restInPeace)
    {
        var name = row.Name;
        // A card of several instruction paragraphs is one spell: each line's own row arranges its part of the board.
        var lines = printed.Select(line => (
            Game: (BoardSpellGame)SpellRowGame.For(InstructionSpellFamily.PartitionOf(line.Reading)),
            Words: line.Reading.Parameters[(line.Reading.Parameters.IndexOf(';') + 1)..])).ToList();
        var replacement = lines.Find(line => line.Game is ConditionedSpellGame
            && line.Words.Contains(ConditionedSpellRow.BasisSeparator, StringComparison.Ordinal));
        if (replacement.Game is not null) lines = [replacement];
        var words = string.Join(". ", lines.Select(line => line.Words));
        using var game = Table.New(variant, ScenarioKit.Library, atLeast: seats);
        var table = Table.Of(game);
        var (you, owner) = (table.You, table.Owner);
        var caster = variant == Variant.Copy ? owner : you;
        game.SetTurn(caster);
        var foe = game.Players.First(p => !ReferenceEquals(p, caster));
        var allLines = PrintedLines.Of(row);
        // CR 702.144a. The spell-body proof keeps the original spell and the copy it arranges.
        if (allLines.Any(line => DemonstrateInAGameTests.ReadsDemonstrate(row, line)))
            game.Script(caster).OtherDeclarativeYesNoAnswer = prompt =>
                prompt.StartsWith(Majik.Core.Keywords.Demonstrate.Keyword, StringComparison.Ordinal) ? false : null;
        var castsAgain = countered && !allLines.Any(line => line.Number > 0 && UncounterableSibling.Is(row, line));
        var destroysThenShrinks = SpellParagraphsInAGameTests.DestroysThenShrinks(name);
        // The first cast and Counterspell are both in the recast's turn history (CR 702.40).
        var stormCopies = castsAgain ? 2 * allLines.Count(line => StormKeywordProofTests.ReadsStorm(row, line)) : 0;
        var copies = countered ? game.Record<SpellCopiedEvent>() : null;
        // CR 608.2b, 707.10c: the copy destroys the shared target, so only the copy's shrink resolves.
        IReadOnlyList<Player> casters = [caster];
        // CR 608.2b: after the copy counters the shared target, the original cannot resolve its untargeted rider.
        var countersThenRider = lines is [(CounterSpellGame, _), (ConditionedSpellGame or PredefinedTokensSpellGame, _)];
        if (variant == Variant.Copy) casters = destroysThenShrinks || countersThenRider ? [you] : [owner, you];
        if (stormCopies > 0) casters = Enumerable.Repeat(caster, 1 + stormCopies).ToArray();
        // CR 608.2b: a copy that keeps "target opponent" on its own controller does nothing at all, on every line.
        if (lines.Any(line => line.Game.TargetsAnOpponent(line.Words)))
            casters = [.. casters.Where(c => !ReferenceEquals(c, foe))];
        // CR 707.10, 608.2b: the copy returns every shared target. The original cannot offer
        // a free cast. Return the original caster's cards so the copier has just its own hand.
        var originalAsked = false;
        if (variant == Variant.Copy && lines is [(ReturnToHandSpellGame, _), (CastFromHandSpellGame, _)])
        {
            casters = [you];
            foe = owner;
            game.Script(owner).QueueFromHand(_ => { originalAsked = true; return null; });
        }
        var boards = lines.Select(line => line.Game.ArrangePrinted(game, casters, foe, row, line.Words)).ToList();
        if (destroysThenShrinks)
        {
            var victim = (Permanent)Put(game, foe, "Rumbling Baloth");
            // The victim survives -3/-3 alone and is outside the shrink board's observations.
            boards.Insert(0, new Board(() => victim.IsPresentOnBattlefield ? "target survived" : "target removed", "target removed")
            {
                Slots = [new TargetSlot([victim], null)]
            });
        }
        if (lines is [(TurnChangeSpellGame, _)] && SpellParagraphsInAGameTests.PumpBeforeEquippedGrant(row) is { } pump)
        {
            // CR 601.2c, 608.2c: the first paragraph has the only target. Stock it apart from the equipped group.
            var recipient = (Permanent)Put(game, foe, "Hill Giant");
            int Delta(string group) => int.Parse(pump.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
            boards.Insert(0, new Board(() => $"{recipient.GetEffectivePower()}/{recipient.GetEffectiveToughness()}",
                $"{3 + Delta("p") * casters.Count}/{3 + Delta("t") * casters.Count}")
            {
                Slots = [new TargetSlot([recipient], null)],
            });
        }
        var board = Together(boards);
        // CR 701.41a. A separately proved support paragraph has an optional target slot before the rider.
        if (allLines.Any(line => line.Text.StartsWith("Support ", StringComparison.OrdinalIgnoreCase)))
            board = board with { Slots = [new TargetSlot([], null), .. ExplicitSlots(board)] };
        // CR 601.2c: for a row preceding a separately proved optional counter placement, choose zero for that other slot.
        if (lines is [(RevealedHandSpellGame, _)] && SpellParagraphsInAGameTests.HasOptionalCountersAfterReveal(row))
            board = board with { Slots = [.. ExplicitSlots(board), new TargetSlot([], null)] };
        // CR 601.2c: the creature that is taken and the Role's creature are two requests, and each may name any creature
        // that either paragraph put out.
        if (lines is [(BorrowCreatureSpellGame, _), (CreateRoleSpellGame, _)] && board.Slots is [var taken, var enchanted])
        {
            object[] creatures = [.. game.Players.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Where(permanent => permanent.HasType(Majik.Core.Cards.Types.CardType.Creature))];
            board = board with { Slots = [taken with { Named = creatures }, enchanted with { Named = creatures }] };
        }
        KeepStormTargets(game.Script(caster), row);
        if (allLines.Any(line => CascadeKeywordProofTests.ReadsCascade(row, line)))
            CascadeKeywordProofTests.DeclineOffers(game.Script(caster));
        var cost = face.Half is not null ? face.ManaCost : row.ManaCost;
        var hasManaCost = !string.IsNullOrEmpty(cost);
        var mana = KeywordLines.Mana(face.Half is not null ? FaceCast.PoolMana(cost) : cost)
            .Replace("X", "", StringComparison.Ordinal)
            + (cost?.Contains("{X}", StringComparison.Ordinal) == true
                ? new string('C', X * Majik.Core.ValueObjects.ManaCost.Parse(cost).XSymbols) : "");
        game.Script(caster).QueueX(X);
        var payment = SupplyCosts();

        if (variant == Variant.Copy)
        {
            board.QueueTargets(game.Script(owner));
            var spell = game.Place(owner, name, ZoneType.Hand);
            game.AddMana(owner, mana);
            (await Cast(owner, spell)).Should().BeTrue($"{name} is cast");
            var original = game.Services.Stack.Top!;
            var copier = game.Place(you, ScenarioKit.SpellCopier, ZoneType.Hand);
            game.AddMana(you, "RR");
            // CR 707.10c: the copier keeps each target, by choosing none anew.
            game.Script(you).QueueTargets([original]);
            for (var i = 0; i < board.RetargetAnswers; i++) game.Script(you).QueueTargets([]);
            (await game.CastAsync(you, copier)).Should().BeTrue("the spell is copied");
        }
        else if (!ReferenceEquals(owner, caster))
        {
            // CR 108.3, 109.5: another player's card is a spell its caster controls.
            var spell = game.Place(owner, name, ZoneType.Exile);
            ExilePlayPermission.Grant(spell, caster,
                hasManaCost ? PermittedCastPrice.ItsManaCost : PermittedCastPrice.WithoutPayingItsManaCost);
            game.AddMana(caster, mana);
            board.QueueTargets(game.Script(caster));
            var way = face.Half is null
                ? PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost
                : CastOptions.Candidates(caster, game.Context(caster)).Single(w => w.Card == spell && face.Matches(w)).Alternative;
            (await game.ActAsync(caster, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue($"{name} is cast");
        }
        else
        {
            var spell = game.Place(caster, name, ZoneType.Hand);
            game.AddMana(caster, mana);
            board.QueueTargets(game.Script(caster));
            (await Cast(caster, spell)).Should().BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
            CheckTargets(game.Script(caster), board, words, payment);
            if (countered)
            {
                await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.Top!);
                if (castsAgain && (countersThenRider || words.Contains("by target sorcery spell is dealt to", StringComparison.Ordinal)))
                {
                    // CR 117.4: resolve Counterspell at the top. The earlier target is still on the stack for the recast.
                    using var scope = game.Game.EnterScope();
                    await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(foe));
                }
                else await game.ResolveAsync();
                // CR 101.2: a spell that can't be countered has resolved; the board below is what it left.
                if (castsAgain)
                {
                    using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, caster);
                    game.AddMana(caster, mana);
                    SupplyCosts();
                    game.Script(caster).QueueX(X);
                    board.QueueTargets(game.Script(caster));
                    (await Cast(caster, spell)).Should().BeTrue($"{name} is cast again");
                    for (var i = 0; i < stormCopies * board.RetargetAnswers; i++)
                        game.Script(caster).QueueTargets([]);
                }
            }
        }

        // CR 614.1: in force as the spell resolves, and no candidate of its targets.
        if (restInPeace) Put(game, foe, ScenarioKit.GraveyardReplacement);
        await game.ResolveAsync();
        copies?.Should().HaveCount(stormCopies);
        await board.Then();
        originalAsked.Should().BeFalse("an original with no legal target does not resolve");
        var expected = board.ExpectedResult();
        // CR 704.5f: the copy resolves first, so a 3/3 it lets its controller cast is there for the original's -3/-3.
        if (variant == Variant.Copy && words.StartsWith("all creatures get -3/-3 until end of turn. you may cast", StringComparison.Ordinal))
            expected = expected.Replace($"Centaur Courser:Battlefield:{you.Name}", $"Centaur Courser:Graveyard:{you.Name}",
                StringComparison.Ordinal);
        board.Observe().Should().Be(expected, $"{name}: {words}");
        game.Services.Stack.GetAll().Should().BeEmpty();

        Card? SupplyCosts()
        {
            var sacrificed = ScenarioKit.SupplyPrintedCastCosts(game, caster, row);
            if (words.Contains("the sacrificed creature's power", StringComparison.Ordinal))
                ObjectAmountWitness.MeasurePayment(game, sacrificed);
            return sacrificed;
        }

        async Task<bool> Cast(Player player, Card spell)
        {
            if (hasManaCost) return await face.CastAsync(game, player, spell);

            // CR 118.6, 118.9: the line of a spell with no mana cost is played under a free cast.
            using var scope = game.Game.EnterScope();
            return await game.Context(player).CastWhileResolving!(player, spell, EffectCast.WithoutPaying(), CancellationToken.None);
        }
    }
}
