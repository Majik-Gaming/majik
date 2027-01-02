using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of the <c>kicked</c> row (CR 702.33e, 702.33g): a spell is cast with and without its kicker on one board, and
/// what it may target and what it leaves behind are worked out here from the printed words, not from the engine's reading.
/// </summary>
internal sealed partial class KickedSpellGame : SpellRowGame
{
    private const string Fixture = "Kicked Fixture";
    private const string Kicker = "{1}";

    // The permanents every board holds: the foe's, then the caster's creature the counters go on.
    private const string Bears = "Grizzly Bears";
    private const string Giant = "Hill Giant";
    private const string Ring = "Sol Ring";
    private const string Circle = "Circle of Protection: Red";
    private const string Land = "Forest";
    private const string Courser = "Centaur Courser";
    private const string StopsBlockOrBorrows = "target creature can't block this turn. If this spell was kicked, "
        + "gain control of that creature until end of turn, untap it, and it gains haste until end of turn";
    private const string DestroyTappedAndScry = "destroy target tapped creature. If this spell was kicked, scry 2";

    private static readonly string[] Foes = [Bears, Giant, Ring, Circle, Land];
    private static readonly string[] Nonland = [Bears, Giant, Ring, Circle, Courser];
    private static readonly string[] Permanents = [Ring, Circle];

    /// <summary>What one way of casting does: what may be chosen (null: no target), the one chosen, and what happens to the
    /// caster: cards drawn, life gained, lands found, Soldiers made and +1/+1 counters on their creature.</summary>
    internal sealed record Way(string[]? Named, string? Chosen, bool Leaves = false, bool ToHand = false, int Drawn = 0, int Life = 0,
        int Lands = 0, bool Tapped = false, int Soldiers = 0, int Counters = 0)
    {
        /// <summary>The +N/+N the chosen creature gets until end of turn; a spell that gives one targets its controller's own.</summary>
        public int Boost { get; init; }
        public int OpponentsDiscard { get; init; }
        public int Scry { get; init; }
    }

    internal sealed record Both(Way Plain, Way Kicked);

    // By the paragraph, the card's name written "~".
    private static readonly Dictionary<string, Both> Printed = new(StringComparer.Ordinal)
    {
        ["return target nonland permanent to its owner's hand. If this spell was kicked, draw a card"] = new(
            new(Nonland, Giant, Leaves: true, ToHand: true), new(Nonland, Giant, Leaves: true, ToHand: true, Drawn: 1)),
        ["destroy target artifact or enchantment. If this spell was kicked, draw two cards"] = new(
            new(Permanents, Ring, Leaves: true), new(Permanents, Ring, Leaves: true, Drawn: 2)),
        ["return target creature to its owner's hand. Draw a card. If this spell was kicked, you gain 3 life"] = new(
            new([Bears, Giant, Courser], Giant, Leaves: true, ToHand: true, Drawn: 1),
            new([Bears, Giant, Courser], Giant, Leaves: true, ToHand: true, Drawn: 1, Life: 3)),
        [StopsBlockOrBorrows] = new(new([Bears, Giant, Courser], Giant), new([Bears, Giant, Courser], Giant)),
        [DestroyTappedAndScry] = new(
            new([Giant], Giant, Leaves: true), new([Giant], Giant, Leaves: true) { Scry = 2 }),
        ["draw two cards. If this spell was kicked, each opponent discards a card"] = new(
            new(null, null, Drawn: 2), new(null, null, Drawn: 2) { OpponentsDiscard = 1 }),
        ["draw two cards. If this spell was kicked, draw three cards instead"] = new(
            new(null, null, Drawn: 2), new(null, null, Drawn: 3)),
        ["search your library for a basic land card, put it onto the battlefield, then shuffle. If this spell was kicked, "
            + "instead search your library for two basic land cards, put them onto the battlefield, then shuffle"] = new(
            new(null, null, Lands: 1), new(null, null, Lands: 2)),
        ["~ deals 4 damage to target creature or planeswalker. If this spell was kicked, you gain 4 life"] = new(
            new([Bears, Giant, Courser], Giant, Leaves: true), new([Bears, Giant, Courser], Giant, Leaves: true, Life: 4)),
        ["search your library for a basic land card, put it onto the battlefield tapped, then shuffle. If this spell was "
            + "kicked, create two 1/1 white Soldier creature tokens"] = new(
            new(null, null, Lands: 1, Tapped: true), new(null, null, Lands: 1, Tapped: true, Soldiers: 2)),
        ["search your library for up to two basic land cards, put them onto the battlefield tapped, then shuffle. If this "
            + "spell was kicked, put two +1/+1 counters on each creature you control"] = new(
            new(null, null, Lands: 2, Tapped: true), new(null, null, Lands: 2, Tapped: true, Counters: 2)),
        ["put a +1/+1 counter on each creature you control. If this spell was kicked, put two +1/+1 counters on each "
            + "creature you control instead"] = new(new(null, null, Counters: 1), new(null, null, Counters: 2)),
        ["exile target artifact or enchantment. If this spell was kicked, exile target nonland permanent instead"] = new(
            new(Permanents, Ring, Leaves: true), new(Nonland, Giant, Leaves: true)),
        ["search your library for a basic land card, put that card onto the battlefield, then shuffle. If this spell was "
            + "kicked, instead search your library for up to two basic land cards, put them onto the battlefield, then shuffle"] = new(
            new(null, null, Lands: 1), new(null, null, Lands: 2)),
        ["destroy target creature or planeswalker with mana value 2 or less. If this spell was kicked, instead destroy "
            + "target creature or planeswalker"] = new(
            new([Bears], Bears, Leaves: true), new([Bears, Giant, Courser], Giant, Leaves: true)),
        ["target creature you control gets +2/+2 until end of turn. If this spell was kicked, put a +1/+1 counter on each "
            + "creature you control"] = new(
            new([Courser], Courser) { Boost = 2 }, new([Courser], Courser, Counters: 1) { Boost = 2 }),
    };

    // The paragraph the family's proof plays: it asks for one target unkicked and another kicked.
    internal const string ProofWords =
        "exile target artifact or enchantment. If this spell was kicked, exile target nonland permanent instead";

    internal override string Row => "kicked";

    internal override IEnumerable<string> OtherWords =>
    [
        "exile target artifact or enchantment. If this spell was kicked, exile target nonland permanent rather",
        "exile target artifact or enchantment. If this spell was kicked, exile the chosen permanent instead",
        "exile target artifact or enchantment. If this spell wasn't kicked, exile target nonland permanent instead",
    ];

    internal override Task PlayCard(string name, Variant variant, int seats = 2) => Play(name, variant, seats);

    internal async Task Play(string name, Variant variant, int seats, bool restInPeace = false)
    {
        if (IsBargainSpell(name))
        {
            await LinkedCastInAGameTests.PlayBargainSpell(name, variant, seats);
            return;
        }
        if (UsesTeamwork(name))
        {
            await TeamworkInAGameTests.Play(name, seats, variant: variant, restInPeace: restInPeace);
            return;
        }
        if (PrintsPrice(name, OptionalPriceKind.Additional))
        {
            await SingleOptionalPriceInAGameTests.Play(name, seats, variant: variant, restInPeace: restInPeace);
            return;
        }
        foreach (var kicked in new[] { false, true })
            await Cast(name, null, variant, seats, kicked, restInPeace);
        if (variant == Variant.Plain && !restInPeace)
        {
            var words = WordsOf(name, null);
            if (words == DestroyTappedAndScry)
                await Cast(name, null, variant, seats, kicked: true, targetUntaps: true);
            if (words == UnpreventableInstead)
                foreach (var kicked in new[] { false, true })
                    await Cast(name, null, variant, seats, kicked, withoutPrevention: true);
        }
    }

    internal static async Task RejectsKickingWithOneLand(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var land = game.Place(you, Land);
        var spell = (Card)game.Place(you, "Bog Down", ZoneType.Hand);
        Pay(game, you, spell, kicked: false);
        game.Script(you).QueueTargets([game.Players[^1]]);
        Assert.False(await CastIt(game, you, you, spell, kicked: true));
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Equal(ZoneType.Hand, spell.Zone);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    internal static async Task TargetSacrificedForKickerIsIllegal(string name, int seats)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = (Card)game.Place(you, name, ZoneType.Hand);
        var sacrificed = Assert.IsAssignableFrom<Card>(Pay(game, you, spell, kicked: true));
        var counters = game.Record<SpellCounteredEvent>();
        game.Script(you).QueueTargets([sacrificed]);
        Assert.True(await CastIt(game, you, you, spell, kicked: true));
        Assert.Equal(ZoneType.Graveyard, sacrificed.Zone);
        await game.ResolveAsync(); // CR 601.2c, 601.2h, 608.2b
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(SpellCounterReason.AllTargetsIllegal,
            Assert.Single(counters, counter => counter.CounteredSpell.Card == spell).Reason);
    }

    // The family supplies the same paragraph on its own, including when it plays the fixture without the line.
    private static string WordsOf(string name, Scene? scene)
    {
        var words = scene is null
            ? LineSplitter.WithoutReminderText(EmbeddedCardRepository.Shared.GetByName(name)!.OracleText!.Split('\n')
                .Single(line => line.Contains("was kicked,", StringComparison.Ordinal))).TrimEnd('.')
            : (string)scene.Facts["words"]!;
        if (scene?.Facts["printed words"] is string printed
            && ReplacementOf(char.ToLowerInvariant(printed[0]) + printed[1..]) is not null)
            words = printed;
        var self = scene is null ? name : (string?)scene.Facts["self"];
        if (self is not null) words = words.Replace(self, "~", StringComparison.Ordinal);
        return words.StartsWith('~') ? words : char.ToLowerInvariant(words[0]) + words[1..];
    }

    private sealed class Board
    {
        private readonly TestGame _game;
        private readonly Dictionary<string, Card> _cards = new(StringComparer.Ordinal);

        internal Board(TestGame game, Player foe, IReadOnlyList<Player> casters)
        {
            _game = game;
            foreach (var name in Foes) _cards[name] = Put(game, foe, name);
            var mine = casters.ToDictionary(player => player, player => Put(game, player, Courser));
            _cards[Courser] = mine[casters[0]];
            Couriers = mine;
            foreach (var player in casters)
            {
                Before[player] = (player.Zones.Hand.GetCards().Count(), player.LifeTotal, Soldiers(player));
                _lands[player] = [.. Lands(player)];
            }
        }

        internal Dictionary<Player, Card> Couriers { get; }

        internal Dictionary<Player, (int Hand, int Life, int Soldiers)> Before { get; } = [];

        private readonly Dictionary<Player, HashSet<Card>> _lands = [];

        internal Card this[string name] => _cards[name];

        // Each caster has a creature of their own for the counters.
        internal IEnumerable<Card> All(string name) => name == Courser ? Couriers.Values : [_cards[name]];

        private static Card Put(TestGame game, Player player, string name)
        {
            var card = game.Place(player, name, ZoneType.Battlefield);
            if (card is Permanent permanent) permanent.ClearSummoningSickness();
            return card;
        }

        private static List<Card> Lands(Player player) =>
            [.. player.Zones.Battlefield.GetCards().OfType<Card>().Where(card => card.HasType(CardType.Land))];

        private static int Soldiers(Player player) =>
            player.Zones.Battlefield.GetCards().Count(card => card is Creature { IsToken: true } token
                && token.Subtypes.Contains(CardSubtype.Soldier));

        /// <summary>What has changed: for each caster, and the foe's permanents that are gone.</summary>
        internal string Observe(IReadOnlyList<Player> casters, Func<Player, int>? cardsDiscarded = null)
        {
            var seen = casters.Select(player =>
            {
                var (hand, life, soldiers) = Before[player];
                var found = Lands(player).Where(card => !_lands[player].Contains(card)).ToList();
                var counters = ((Permanent)Couriers[player]).Counters.Count(CounterType.PlusOnePlusOne);
                return $"drew {player.Zones.Hand.GetCards().Count() - hand + (cardsDiscarded?.Invoke(player) ?? 0)} "
                    + $"life {player.LifeTotal - life} lands {found.Count} tapped {found.Count(card => ((Permanent)card).IsTapped)} "
                    + $"soldiers {Soldiers(player) - soldiers} counters {counters}";
            });
            var gone = Foes.Where(name => this[name].Zone != ZoneType.Battlefield).Order(StringComparer.Ordinal);
            return $"{string.Join(" | ", seen)}; gone {string.Join(",", gone)}";
        }

        // <paramref name="returnedTo"/> is the caster who owns a permanent returned to a hand, if a caster does.
        internal static string Expect(IReadOnlyList<Player> casters, IReadOnlyList<Way?> ways, IEnumerable<string> gone,
            Player? returnedTo)
        {
            var seen = ways.Select((way, index) => way is null
                ? $"drew {(casters[index] == returnedTo ? 1 : 0)} life 0 lands 0 tapped 0 soldiers 0 counters 0"
                : $"drew {way.Drawn + (casters[index] == returnedTo ? 1 : 0)} life {way.Life} lands {way.Lands} tapped {(way.Tapped ? way.Lands : 0)} "
                    + $"soldiers {way.Soldiers} counters {way.Counters}");
            return $"{string.Join(" | ", seen)}; gone {string.Join(",", gone.Order(StringComparer.Ordinal))}";
        }
    }

    /// <summary>One cast of a pool card, or of the fixture instant with <paramref name="fixture"/>'s spell.</summary>
    private async Task Cast(string name, SpellDef? fixture, Variant variant, int seats, bool kicked, bool restInPeace = false,
        bool countered = false, Scene? scene = null, bool targetUntaps = false, bool withoutPrevention = false)
    {
        using var game = scene is null ? Table.New(variant, ScenarioKit.Library, atLeast: seats) : null;
        var at = scene?.Game ?? game!;
        var table = Table.Of(at);
        var (you, owner) = (table.You, table.Owner);
        var caster = variant == Variant.Copy ? owner : you;
        at.SetTurn(caster);
        var foe = at.Players.First(player => !ReferenceEquals(player, caster));
        // The copy's controller resolves first, then the spell it copied.
        Player[] casters = variant == Variant.Copy ? [you, owner] : [caster];
        var words = WordsOf(name, scene);
        Card PlaceSpell()
        {
            if (scene is not null) return (Card)at.Place(you, DefinitionBuild.Build(FixtureOf(fixture), you), ZoneType.Hand);
            var card = (Card)at.Place(owner, name, ReferenceEquals(owner, caster) ? ZoneType.Hand : ZoneType.Exile);
            if (card.Zone == ZoneType.Exile) ExilePlayPermission.Grant(card, caster, PermittedCastPrice.ItsManaCost);
            return card;
        }

        if (ReplacementOf(words) is { } replacement)
        {
            await CastReplacement(at, table, PlaceSpell(), replacement, kicked, restInPeace, countered, scene,
                omitLine: scene is not null && fixture is null);
            return;
        }

        if (RewardOf(words) is { } reward)
        {
            await CastReward(at, table, PlaceSpell(), reward, kicked, restInPeace, countered, scene,
                omitLine: scene is not null && fixture is null);
            return;
        }

        if (HasAdditionalBoard(words))
        {
            await CastAdditional(at, table, PlaceSpell(), words, kicked, restInPeace, countered, scene,
                omitLine: scene is not null && fixture is null, withoutPrevention);
            return;
        }

        if (AmountOf(words) is { } amount)
        {
            await CastAmount(at, table, PlaceSpell(), amount, kicked, restInPeace, countered, scene,
                omitLine: scene is not null && fixture is null);
            return;
        }

        if (HasReferenceBoard(words))
        {
            await CastReference(at, table, PlaceSpell(), words, kicked, restInPeace, countered, scene,
                omitLine: scene is not null && fixture is null);
            return;
        }

        if (words == CounterWords)
        {
            await CastCounter(at, table, PlaceSpell(), variant, kicked, restInPeace, countered);
            // Checked as it is played; the runner's later check has nothing more to read.
            if (scene is not null) Verify(scene, () => { });
            return;
        }

        if (!Printed.TryGetValue(words, out var both)) throw new InvalidOperationException($"No board says \"{words}\".");
        var way = kicked ? both.Kicked : both.Plain;
        var discardTest = both.Kicked.OpponentsDiscard > 0;
        if (discardTest) DiscardInstructionGame.FillHands(at);
        var discarded = discardTest ? at.Record<DiscardedEvent>() : null;
        var board = new Board(at, foe, casters);
        if (words is DestroyTappedAndScry or StopsBlockOrBorrows) ((Permanent)board[Giant]).Tap();
        var scries = both.Kicked.Scry > 0 ? at.Record<KeywordActionEvent>() : null;
        var spell = PlaceSpell();
        if (countered) kicked = true;
        var first = countered ? both.Kicked : way;
        Pay(at, caster, spell, kicked);
        Card Target(string permanent) => first.Boost > 0 ? board.Couriers[caster] : board[permanent];
        if (first.Chosen is { } chosen) at.Script(caster).QueueTargets([Target(chosen)]);
        (await CastIt(at, caster, owner, spell, kicked)).Should().BeTrue($"{spell.Name} is cast (kicked: {kicked})");
        if (first.Named is { } named)
            at.Script(caster).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates.Should()
                .BeEquivalentTo(first.Boost > 0 ? [board.Couriers[caster]] : named.SelectMany(permanent => board.All(permanent)),
                    $"{spell.Name} kicked: {kicked} names these");

        if (countered)
        {
            await ScenarioKit.Cast(at, foe, "Counterspell", "UU", at.Services.Stack.GetAll().Single());
            await at.ResolveAsync();
            using (at.Game.EnterScope()) at.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, caster);
            kicked = false;
            Pay(at, caster, spell, kicked);
            if (way.Chosen is { } again) at.Script(caster).QueueTargets([Target(again)]);
            (await CastIt(at, caster, owner, spell, kicked)).Should().BeTrue($"{spell.Name} is cast again");
        }

        if (variant == Variant.Copy)
        {
            var original = at.Services.Stack.GetAll().Single();
            var copier = at.Place(you, ScenarioKit.SpellCopier, ZoneType.Hand);
            at.AddMana(you, "RR");
            // CR 707.10c: it keeps its targets, by choosing none anew.
            at.Script(you).QueueTargets([original]);
            if (way.Chosen is not null) at.Script(you).QueueTargets([]);
            (await at.CastAsync(you, copier)).Should().BeTrue("the spell is copied");
        }

        // CR 614.1: in force as the spell resolves, and no candidate of its targets.
        if (restInPeace) at.Place(foe, ScenarioKit.GraveyardReplacement);
        // CR 608.2b: the sole target is now illegal. The paid kicker cannot make the spell scry.
        if (targetUntaps) ((Permanent)board[Giant]).Untap();
        await at.ResolveAsync();

        var gone = !targetUntaps && way.Leaves && Foes.Contains(way.Chosen) ? [way.Chosen!] : Array.Empty<string>();
        // CR 608.2b: the original's only target left with the copy, so it does nothing.
        var ways = variant == Variant.Copy ? new[] { way, way.Leaves ? null : way } : [targetUntaps ? null : way];
        // And "you control" is illegal for the copy, which another player controls, so the copy does nothing.
        if (variant == Variant.Copy && way.Boost > 0) ways = [null, way];
        // Counters put on each creature of its controller by both spells land on each one's own.
        var seen = board.Observe(casters, discarded is null ? null
            : seat => discarded.Count(item => item.Player == seat));
        var expected = Board.Expect(casters, ways, gone, way.ToHand && casters.Contains(foe) ? foe : null);
        if (scries is not null)
        {
            seen += "; scry " + string.Join(",", casters.Select(seat => scries
                .Where(action => action.Action == KeywordActionFamilies.Scry && action.Player == seat).Sum(action => action.Amount)));
            expected += "; scry " + string.Join(",", ways.Select(effect => effect?.Scry ?? 0));
        }
        if (discarded is not null)
        {
            var counts = at.Players.Select(seat => ways.Select((effect, i) =>
                seat == casters[i] ? 0 : effect?.OpponentsDiscard ?? 0).Sum());
            seen += "; discard " + string.Join(",", at.Players.Select(seat => discarded.Count(item => item.Player == seat)));
            expected += "; discard " + string.Join(",", counts);
        }
        if (way.Boost > 0)
        {
            seen += "; boosted " + PowerAndToughness(board.Couriers[caster]);
            var counters = way.Counters;
            expected += $"; boosted {3 + way.Boost + counters}/{3 + way.Boost + counters}";
        }
        if (words == StopsBlockOrBorrows)
        {
            var target = (Permanent)board[Giant];
            var blocks = !at.Services.Effects.HasRestriction(target, Majik.Core.Effects.CombatRestriction.CannotBlock);
            seen += $"; block {blocks} controller {target.Controller?.Id} tapped {target.IsTapped} haste {target.HasEffectiveKeyword("Haste")}";
            expected += $"; block False controller {(kicked ? caster : foe).Id} tapped {!kicked} haste {kicked}";
        }
        Verify(scene, () => seen.Should().Be(expected, $"{name}, kicked: {kicked}, {variant}, {seats} seats"));
        at.Services.Stack.GetAll().Should().BeEmpty();
        at.Players.All(player => player.ManaPool.IsEmpty).Should().BeTrue($"{name}: every pool was spent");
    }

    private static string PowerAndToughness(Card card) =>
        $"{((Permanent)card).GetEffectivePower()}/{((Permanent)card).GetEffectiveToughness()}";
    private const string CounterWords =
        "counter target spell with mana value 2 or less. If this spell was kicked, instead counter target spell";

    // CR 701.6a: the foe has a creature spell of mana value 6 and a spell of mana value 1 on the stack. Unkicked only the
    // second may be chosen; kicked either. The chosen one is countered and no other; a spell that was countered first
    // does nothing (CR 608.2b).
    private static async Task CastCounter(TestGame game, Table table, Card spell, Variant variant, bool kicked,
        bool restInPeace, bool countered)
    {
        var (you, owner) = (table.You, table.Owner);
        var caster = variant == Variant.Copy ? owner : you;
        var foe = game.Players.First(player => !ReferenceEquals(player, caster));
        game.SetTurn(foe);
        var big = game.Place(foe, "Craw Wurm", ZoneType.Hand);
        var bigSpell = await CannotBeCounteredGames.Cast(game, foe, big, "4GG");
        var small = game.Place(foe, "Shock", ZoneType.Hand);
        var smallSpell = await CannotBeCounteredGames.Cast(game, foe, small, "R", caster);
        object[] legal = kicked ? [bigSpell, smallSpell] : [smallSpell];
        var chosen = kicked ? bigSpell : smallSpell;
        var events = game.Record<Majik.Core.Domain.DomainEvents.SpellCounteredEvent>();

        Pay(game, caster, spell, kicked);
        game.Script(caster).QueueTargets([chosen]);
        (await CastIt(game, caster, owner, spell, kicked)).Should().BeTrue($"{spell.Name} is cast (kicked: {kicked})");
        game.Script(caster).TargetRequestsSeen[^1].LegalCandidates.Should().BeEquivalentTo(legal, $"{spell.Name} kicked: {kicked}");

        if (countered) await ScenarioKit.Cast(game, foe, "Counterspell", "UU", chosen);
        if (variant == Variant.Copy)
        {
            var original = game.Services.Stack.Top!;
            var copier = game.Place(you, ScenarioKit.SpellCopier, ZoneType.Hand);
            game.AddMana(you, "RR");
            game.Script(you).QueueTargets([original]);
            game.Script(you).QueueTargets([]);
            (await game.CastAsync(you, copier)).Should().BeTrue("the spell is copied");
        }

        if (restInPeace) game.Place(foe, ScenarioKit.GraveyardReplacement);
        await game.ResolveAsync();

        events.Where(e => e.Reason != Majik.Core.Domain.DomainEvents.SpellCounterReason.AllTargetsIllegal)
            .Select(e => e.CounteredSpell).Should().Equal([chosen], $"{spell.Name}, kicked: {kicked}");
        (kicked ? big : small).Zone.Should().Be(restInPeace ? ZoneType.Exile : ZoneType.Graveyard);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    // CR 702.33a: the printed cost does not pay the kicker.
    private static async Task<bool> CastIt(TestGame game, Player caster, Player owner, Card card, bool kicked)
    {
        var way = ReferenceEquals(owner, caster) || card.Zone == ZoneType.Hand
            ? null
            : PlayPermissions.Casts(caster, game.Players, game.Alice, 1).Single(cast => cast.Card == card).Cost;
        IAdditionalCost[] kicker = !kicked ? [] : PrintedCastCosts.Kicker(card) is { } mana
            ? [mana] : [new KickerPayment(card.Ref, 0, Assert.Single(card.PrintedKickers))];
        return await game.ActAsync(caster, new PriorityAction.CastSpell(card, [], AlternativeCost: way, AdditionalCosts: kicker));
    }

    // The printed cost and the kicker go in apart: their digits do not add up as one string.
    private static ICard? Pay(TestGame game, Player caster, Card card, bool kicked)
    {
        game.AddMana(caster, SpellLines.Mana(card.ManaCost));
        if (!kicked) return null;
        var printed = Assert.Single(card.PrintedKickers);
        if (card.Name != Fixture)
            Assert.Contains(printed.ManaText, EmbeddedCardRepository.Shared.GetByName(card.Name)!.OracleText);

        ICard? singleSacrifice = null;
        foreach (var part in printed.Costs)
        {
            switch (part)
            {
                case CostDef.Mana mana:
                    game.AddMana(caster, SpellLines.Mana(mana.Cost));
                    break;
                case CostDef.Sacrifice { Noun: "a creature" or "an artifact or creature", Count: 1 }:
                    singleSacrifice = game.Place(caster, "Ornithopter");
                    break;
                case CostDef.Sacrifice { Noun: "a land" or "two lands" } lands:
                    var payment = Enumerable.Range(0, lands.Count).Select(_ => game.Place(caster, Land)).ToArray();
                    game.Script(caster).QueueChoice(_ => payment);
                    singleSacrifice = payment.Length == 1 ? payment[0] : null;
                    break;
                default:
                    throw new InvalidOperationException($"Arrange {part} for this kicker.");
            }
        }
        return singleSacrifice;
    }

    private static CardDefinition FixtureOf(SpellDef? spell)
    {
        var definition = CardDefinition.Instant(Fixture, "{2}").WithAbility(new KickerDef(Kicker));
        if (spell is not null)
            definition.Spell(targets => { foreach (var target in spell.Targets) targets.Target(target); },
                spell.Effect, spell.Kicked, spell.Wording);
        return definition.Build();
    }

    internal static string? LinkedPriceWitness(SpellDef? spell) => spell switch
    {
        { PaidKind: OptionalPriceKind.Teamwork, Effect: EffectDef.Exile } => "Cruel Alliance",
        { PaidKind: OptionalPriceKind.Teamwork, Effect: EffectDef.Sequence } => "Timeline Inquiry",
        { PaidKind: OptionalPriceKind.Additional, Effect: EffectDef.DealDamage } => "Voltage Surge",
        { PaidKind: OptionalPriceKind.Additional } => "Undergrowth",
        _ => null,
    };

    internal override Task PlaySpell(SpellDef? spell, Scene scene)
    {
        if (scene.Facts.GetValueOrDefault("bargain spell") is string bargainer)
            return LinkedCastInAGameTests.PlayBargainSpellReading(scene.Game, bargainer, spell);
        if (scene.Facts.GetValueOrDefault("linked spell") is not string name)
            return Cast(Fixture, spell, Variant.Plain, 2, kicked: true, scene: scene);

        var face = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0];
        var price = OptionalCastPriceDef.Of(face)!;
        // A control without the linked reward still casts and pays, with the plain effect in either case.
        var builder = name == "Cruel Alliance" ? CardDefinition.Sorcery(name, face.Printed.ManaCost!)
            : CardDefinition.Instant(name, face.Printed.ManaCost!);
        var fixture = builder.WithSpell(spell ?? new SpellDef(face.Spell!.Targets, face.Spell.Effect)).WithAbility(price).Build();
        return price.Kind == OptionalPriceKind.Teamwork ? TeamworkInAGameTests.Play(name, 2, fixture: fixture)
            : SingleOptionalPriceInAGameTests.Play(name, 2, fixture: fixture);
    }

    // A whole-card game checks at once. The proof runner calls Check after taking the scene's snapshot.
    private static void Verify(Scene? scene, System.Action check)
    {
        if (scene is null) check();
        else scene.Facts["check"] = check;
    }

    internal void Check(Scene scene)
    {
        if (!scene.Facts.ContainsKey("bargain spell") && !scene.Facts.ContainsKey("linked spell"))
            ((System.Action)scene.Facts["check"]!)();
    }

    internal override void Check(Snapshot before, Snapshot after) =>
        throw new InvalidOperationException("A board game is checked against its scene.");

    private static bool IsBargainSpell(string name) => EmbeddedCardRepository.Shared.GetByName(name)?.OracleText?.Contains(
        LinkedCastInAGameTests.BargainSpellClause, StringComparison.Ordinal) == true;

    private static bool UsesTeamwork(string name) => PrintsPrice(name, OptionalPriceKind.Teamwork);

    private static bool PrintsPrice(string name, OptionalPriceKind kind) => EmbeddedCardRepository.Shared.GetByName(name) is { } card
        && OptionalCastPriceFamily.Prints(card, kind);

    internal Task CounteredThenCastAgain(string name) => IsBargainSpell(name)
        ? LinkedCastInAGameTests.PlayBargainSpell(name, Variant.Plain, 2, countered: true)
        : UsesTeamwork(name) ? TeamworkInAGameTests.Play(name, 2, countered: true)
        : PrintsPrice(name, OptionalPriceKind.Additional) ? SingleOptionalPriceInAGameTests.Play(name, 2, countered: true)
        : Cast(name, null, Variant.Plain, 2, kicked: false, countered: true);
}
