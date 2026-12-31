using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Abilities;
using Majik.Core.Primitives;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Tokens;
using Majik.Core.Services;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>
/// The game of a line that counts something into the card's own size (CR 208.2a, 604.3, 611.3a, 613.4), made from the
/// count the family's reading defines. Objects are put one at a time where the count looks: cards of each kind, yours and
/// an opponent's, attached to the card and to another, and a card of each subtype the count names. After each, the size
/// is what the count says of the printed characteristics of what has been put, worked out here and not by the engine's
/// filter. A count that no object raises, or that every object raises, proves nothing and fails.
/// </summary>
internal static class CountedSizeGame
{
    private static readonly string[] Fixtures =
    [
        "Forest", "Swamp", "Island", "Mountain", "Plains", "Snow-Covered Swamp", "Snow-Covered Forest", "Memnite",
        "Grizzly Bears", "Hill Giant", "Darksteel Relic", "Darksteel Citadel", "Shock", "Divination", "Murder",
        "Llanowar Elves", "Typhoid Rats", "Walking Corpse", "Elite Vanguard", "Storm Crow", "Phantasmal Bear",
        "Goblin Piker", "Pacifism", "Flight", "Swiftfoot Boots", "Wall of Stone", "Isamaru, Hound of Konda", "Scurrid Colony",
        "Ornithopter", "Stomping Ground", "Colossal Dreadmaw", "Coralhelm Guide", "Darksteel Gargoyle",
    ];

    /// <summary>One thing put where the count can look.</summary>
    internal sealed record Put(Card Card, CardEntity Row, bool Yours, ZoneType Zone, bool OnSource, bool IsSource = false)
    {
        internal IReadOnlyList<CardSubtype> AddedLandTypes { get; init; } = [];
        internal IEnumerable<CardSubtype> Subtypes => Types(Row).Subtypes.Concat(AddedLandTypes);
        internal string? GrantedKeyword { get; init; }
    }

    internal static async Task Play(string name, IReadOnlyList<FoundLine> lines)
    {
        foreach (var line in lines)
            foreach (var seats in new[] { 2, 4 }) await PlayLine(name, line, seats);
    }

    internal static async Task PlayAtSeats(string name, IEnumerable<FoundLine> lines, int seats)
    {
        foreach (var line in lines) await PlayLine(name, line, seats);
    }

    private static async Task PlayLine(string name, FoundLine line, int seats)
    {
        var family = FamilyRegistry.LineFamily(line.Reading.Family);
        var (power, toughness) = Quantities(family.Define(line.Reading)!.Value.Single());
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        // CR 305.7, 613.1d, 613.4a: a printed additive land clause already applies when the size is set.
        var landTypes = PrintedLines.Of(row).Where(printed => printed.Text.StartsWith("Lands you control are ", StringComparison.Ordinal)
                && printed.Text.Contains(" in addition to their other types", StringComparison.Ordinal))
            .SelectMany(printed => StaticBaseAndTypeLinesInAGameTests.BasicLandTypesIn(printed.Text)).Distinct().ToArray();
        var basePower = Printed(row.Power);
        var baseToughness = Printed(row.Toughness);
        // CR 208.2a: each stat is what its value says, or the printed number.
        var counts = new[] { power.Value, toughness.Value }.OfType<Quantity>().SelectMany(Leaves).Distinct().ToList();
        counts.Should().NotBeEmpty($"{name} counts something");

        TestSeat Seat() => new(Deck: ScenarioKitDeck);
        using var game = seats == 2 ? new TestGame(Seat(), Seat(), playersGame: true)
            : new TestGame(Seat(), Seat(), Seat(), dave: Seat(), playersGame: true);
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        if (counts.Contains(Quantity.YourLife)) game.Alice.SetLifeTotal(7);
        var cda = line.Reading.Family == Majik.Core.CardText.Families.CountedSizeFamily.FamilyName;
        var hand = new Put(card, row, true, ZoneType.Hand, false, IsSource: true);
        if (cda)
        {
            int InHand((Quantity? Value, int Each) stat, int printed) =>
                printed + (stat.Value is { } count ? Count(count, [hand], game.Alice) * stat.Each : 0);
            card.CardPowerAndToughness().Should().Be((InHand(power, basePower), InHand(toughness, baseToughness)));
        }
        Table.Count();
        var triggers = game.Services.Triggers;
        var mark = triggers.PendingCount;
        game.MoveOntoBattlefield(game.Alice, card);
        if (!card.IsEffectivelyCreature())
            game.Services.Effects.Register(TypeEffects.AddType(card, CardType.Creature));
        // The entry trigger has its own line game.
        triggers.Withdraw(triggers.QueuedSince(mark));
        card.ClearSummoningSickness();
        var puts = new List<Put> { new(card, row, true, ZoneType.Battlefield, false, IsSource: true) };

        int Value(Quantity? value) => value is null ? 0 : Count(value, puts, game.Alice);
        (int, int) Expected() => (basePower + Value(power.Value) * power.Each, baseToughness + Value(toughness.Value) * toughness.Each);
        // What the count alone says, to tell a put that raised it from one that did not.
        int Total() => counts.Sum(c => Count(c, puts, game.Alice));

        void Holds(string why) => $"{why}: {card.GetEffectivePower()}/{card.GetEffectiveToughness()}".Should().Be(
            $"{why}: {Expected().Item1}/{Expected().Item2}",
            $"{name} counts what it prints");

        Holds("with nothing but the card");
        var raised = 0;
        var still = 0;
        foreach (var subtype in counts.Where(count => FilterContains<ObjectFilter.IsAToken>(count)).SelectMany(SubtypesOf).Distinct())
        {
            var before = Total();
            var token = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1, [subtype]), game.Alice, game.Services.Zones);
            puts.Add(new Put(token, new CardEntity { Name = token.Name, TypeLine = $"Creature — {subtype}" },
                true, ZoneType.Battlefield, false));
            Holds($"with a {subtype} token");
            if (Total() > before) raised++;
        }
        if (counts.Any(count => FilterContains<ObjectFilter.IsTransformed>(count)))
        {
            const string nameOfFixture = "Delver of Secrets // Insectile Aberration";
            var transform = (Permanent)game.Place(game.Alice, nameOfFixture);
            puts.Add(new Put(transform, EmbeddedCardRepository.Shared.GetByName(nameOfFixture)!,
                true, ZoneType.Battlefield, false));
            Holds("with a front face up");
            using (game.Game.EnterScope())
                Transforming.Transform(ResolutionContext.For(game.Alice, null, game.Context(), null), transform).Should().BeTrue();
            Holds("after it transforms");
            raised++;
        }
        var zones = counts.Select(ZoneOf).Distinct().Where(z => z != ZoneType.Battlefield).ToList();
        var countsKeywords = counts.Any(count => FilterContains<ObjectFilter.WithKeyword>(count));
        foreach (var fixture in Fixtures.Concat(counts.SelectMany(ExtraFixtures)).Distinct(StringComparer.Ordinal))
        {
            var printed = EmbeddedCardRepository.Shared.GetByName(fixture)!;
            var (types, subtypes, _) = Types(printed);
            var permanent = !types.Contains(CardType.Instant) && !types.Contains(CardType.Sorcery);
            var places = new List<(ZoneType Zone, bool OnSource, bool OnOther)>();
            places.AddRange(zones.Select(zone => (zone, false, false)));
            if (permanent)
            {
                places.Add((ZoneType.Battlefield, false, false));
                if ((subtypes.Contains(CardSubtype.Aura) || subtypes.Contains(CardSubtype.Equipment))
                    && !(countsKeywords && fixture == "Flight"))
                {
                    // An Aura that stops its creature attacking is not put on the card, which attacks at the end.
                    if (fixture != "Pacifism") places.Add((ZoneType.Battlefield, true, false));
                    places.Add((ZoneType.Battlefield, false, true));
                }
            }
            foreach (var (where, onSource, onOther) in places)
            foreach (var player in game.Players)
            {
                var yours = ReferenceEquals(player, game.Alice);
                var before = Total();
                var sameSource = fixture == name && counts.Any(count => FilterContains<ObjectFilter.HasName>(count));
                var makeToken = where == ZoneType.Battlefield && (sameSource || counts.Any(count => FilterContains<ObjectFilter.IsAToken>(count)));
                var made = makeToken && !onSource && !onOther && (sameSource || types.Contains(CardType.Creature))
                    ? TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1, subtypes,
                        ExtraTypes: [.. types.Where(t => t != CardType.Creature)], Named: printed.Name), player, game.Services.Zones)
                    : game.Place(player, fixture, where);
                if (where == ZoneType.Battlefield && types.Contains(CardType.Creature)
                    && counts.Any(count => FilterContains<ObjectFilter.WithCounters>(count)
                        || FilterContains<ObjectFilter.IsModified>(count)))
                    using (game.Game.EnterScope()) ((Permanent)made).Counters.Add(CounterType.PlusOnePlusOne, 1);
                if (onSource) ((Permanent)made).AttachTo(card);
                if (onOther) ((Permanent)made).AttachTo((Permanent)game.Place(game.Bob, "Wall of Stone"));
                puts.Add(new Put(made, printed, yours, where, onSource)
                {
                    AddedLandTypes = yours && where == ZoneType.Battlefield && types.Contains(CardType.Land) ? landTypes : [],
                });
                if (onOther) puts.Add(new Put((Card)((Permanent)made).AttachedTo!, EmbeddedCardRepository.Shared.GetByName("Wall of Stone")!,
                    false, ZoneType.Battlefield, false));
                Holds($"{(yours ? "your" : "their")} {fixture} {where}{(onSource ? " on it" : onOther ? " on another" : "")}");
                if (Total() == before) still++;
                else raised++;
            }
        }
        foreach (var keyword in counts.OfType<Quantity.CountOf>()
            .SelectMany(count => KeywordsIn(count.Selector)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var player in game.Players)
            {
                var creature = (Permanent)game.Place(player, "Hill Giant");
                var fixture = new Put(creature, EmbeddedCardRepository.Shared.GetByName(creature.Name)!,
                    player == game.Alice, ZoneType.Battlefield, false);
                puts.Add(fixture);
                Holds($"with {player.Name}'s creature without {keyword}");
                var before = Total();
                // CR 613.1f, 613.4a: changing the abilities changes the count immediately.
                game.Services.Effects.Register(AbilityEffects.Grant(creature, keyword));
                puts[^1] = fixture with { GrantedKeyword = keyword };
                Holds($"after {player.Name}'s creature gains {keyword}");
                if (Total() > before) raised++;
                game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(creature, keyword));
                puts[^1] = fixture;
                Holds($"after {player.Name}'s creature loses {keyword}");
                game.Services.Effects.ExpireEndOfTurn();
                puts[^1] = fixture with { GrantedKeyword = keyword };
                Holds($"after {player.Name}'s creature regains {keyword}");
            }
        }
        if (counts.Contains(Quantity.YourLife))
        {
            var before = Total();
            game.Alice.LoseLife(1);
            Holds("its controller loses life");
            Total().Should().BeLessThan(before);
        }
        else raised.Should().BePositive($"{name}: something put raises its count");
        still.Should().BePositive($"{name}: something put is not counted");

        // CR 110.5: "untapped" and "tapped" are asked of the permanent now. A counted one is turned and turned back.
        if (counts.Any(count => FilterContains<ObjectFilter.IsTappedNow>(count)))
        {
            var before = Total();
            var turned = puts.Where(put => !put.IsSource && put.Zone == ZoneType.Battlefield).Select(put => (Permanent)put.Card).First(permanent =>
            {
                permanent.Tap();
                if (Total() != before) return true;
                permanent.Untap();
                return false;
            });
            Holds($"{turned.Name} is tapped");
            turned.Untap();
            Holds($"{turned.Name} is untapped");
            Total().Should().Be(before);
        }

        // Counted things leave and the count follows. A count of different types falls only with the last card of one,
        // so they go one at a time until it does. A life total has nothing to remove.
        if (!counts.Contains(Quantity.YourLife))
        {
            var all = Total();
            for (var i = puts.Count - 1; i > 0 && Total() == all; i--)
            {
                var gone = puts[i];
                if (gone.Card.Zone != gone.Zone) continue;
                game.Services.Zones.MoveCard(gone.Card, gone.Zone, ZoneType.Exile);
                puts.RemoveAt(i);
                Holds($"{gone.Row.Name} leaves");
            }
            Total().Should().BeLessThan(all, $"{name}: counted things left");
        }

        if (card.HasEffectiveKeyword("Defender") || card.GetEffectivePower() <= 0 || card.GetEffectiveToughness() <= 0) return;
        game.CheckStateBasedActions();
        card.Zone.Should().Be(ZoneType.Battlefield);
        // Read as the damage is dealt: the turn's draw changes a count of cards before it, and the cleanup discard after.
        var dealt = -1;
        game.Services.EventBus.Subscribe<CombatDamageDealtEvent>(damage =>
        {
            if (ReferenceEquals(damage.Source, card) && ReferenceEquals(damage.TargetPlayer, game.Bob))
                dealt = Math.Max(0, dealt) + card.GetEffectivePower();
        });
        OtherLines.DeclineMyriad(game, game.Alice, game.Bob, [card]);
        var fought = await KeywordLines.Fight(game, game.Alice, [card]);
        fought.DealtBy(card, game.Bob).Should().Be(dealt, $"{name} deals the damage of its size");
    }

    private static string[] ScenarioKitDeck => ScenarioKit.Library;

    /// <summary>The game of a counted static bonus (CR 611.3a, 613.4c): an Equipment or an Aura on a creature, or a group's
    /// source beside a creature of each player. Counted things are put one at a time where the count looks, and after
    /// each every creature has exactly what the printed count says, keywords included; then the source changes
    /// controller, is copied and leaves (CR 109.5, 707.2, 603.10a).</summary>
    internal static async Task PlayBonus(string name, IReadOnlyList<FoundLine> lines)
    {
        foreach (var line in lines)
            foreach (var seats in new[] { 2, 4 }) await PlayBonusLine(name, line, seats);
    }

    private static async Task PlayBonusLine(string name, FoundLine line, int seats)
    {
        var family = FamilyRegistry.LineFamily(line.Reading.Family);
        var defined = (AbilityDef.Static)family.Define(line.Reading)!.Value.Single();
        var ((power, powerEach), (toughness, toughnessEach)) = Quantities(defined);
        var keywords = defined.Effect.Parts.OfType<LayerPart.Abilities>()
            .SelectMany(part => ((AbilityChange.AddAbilities)part.Change).Added).Cast<AbilityDef.Keyword>()
            .Select(keyword => keyword.Name).ToList();
        var members = defined.Effect.Affects as ZoneSelector;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var mastodon = EmbeddedCardRepository.Shared.GetByName("Siege Mastodon")!;
        var counts = new[] { power, toughness }.OfType<Quantity>().SelectMany(Leaves).Distinct().ToList();
        counts.Should().NotBeEmpty($"{name} counts something");

        TestSeat Seat() => new(Deck: ScenarioKitDeck);
        using var game = seats == 2 ? new TestGame(Seat(), Seat(), playersGame: true)
            : new TestGame(Seat(), Seat(), Seat(), dave: Seat(), playersGame: true);
        Table.Count();
        var players = game.Players.ToList();
        var puts = new List<Put>();
        Creature Host(Player player)
        {
            var host = (Creature)game.Place(player, "Siege Mastodon");
            puts.Add(new Put(host, mastodon, ReferenceEquals(player, game.Alice), ZoneType.Battlefield, false));
            return host;
        }
        var first = Host(game.Alice);
        var second = Host(game.Alice);
        var theirs = Host(game.Bob);
        var hosts = new[] { first, second, theirs };

        var aura = row.TypeLine.Contains("Aura", StringComparison.Ordinal);
        var source = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var triggers = game.Services.Triggers;
        var mark = triggers.PendingCount;
        game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Alice,
            auraEntry: aura ? AuraEntry.AttachedTo(first) : null);
        // What the source's entry triggered is its other lines' proof.
        triggers.Withdraw(triggers.QueuedSince(mark));
        if (members is null && !aura) source.AttachTo(first);
        var put = new Put((Card)source, row, true, ZoneType.Battlefield, false, IsSource: true);
        puts.Add(put);

        var attachedTo = new List<Creature> { first };
        var flipped = false;
        var sources = 1;

        void Holds(string why)
        {
            var counted = flipped ? puts.Select(p => p with { Yours = !p.Yours || p.IsSource }).ToList() : puts;
            var you = flipped ? players[1] : game.Alice;
            var p = power is null ? 0 : Count(power, counted, you) * powerEach;
            var t = toughness is null ? 0 : Count(toughness, counted, you) * toughnessEach;
            foreach (var host in hosts)
            {
                var affected = members is null
                    ? attachedTo.Contains(host)
                    : Matches(members.Filter, counted.First(c => ReferenceEquals(c.Card, host)), you);
                var times = !affected ? 0 : members is null ? 1 : sources;
                $"{why}: {host.GetEffectivePower()}/{host.GetEffectiveToughness()}".Should().Be(
                    $"{why}: {3 + p * times}/{5 + t * times}", $"{name} counts what it prints at {seats} seats");
                foreach (var keyword in keywords)
                    host.HasEffectiveKeyword(keyword).Should().Be(affected, $"{name}: {why}, {keyword}");
            }
        }

        Holds("with nothing counted yet");
        var raised = 0;
        var still = 0;
        int Total() => counts.Sum(c => Count(c, puts, game.Alice));
        var zones = counts.Select(ZoneOf).Distinct().Where(z => z != ZoneType.Battlefield).ToList();
        foreach (var fixture in Fixtures.Concat(counts.SelectMany(ExtraFixtures)).Distinct(StringComparer.Ordinal))
        {
            var printed = EmbeddedCardRepository.Shared.GetByName(fixture)!;
            var types = Types(printed).Types;
            var places = zones.ToList();
            if (!types.Contains(CardType.Instant) && !types.Contains(CardType.Sorcery)) places.Add(ZoneType.Battlefield);
            foreach (var where in places)
            foreach (var player in players.Take(seats == 2 ? 2 : 3))
            {
                var yours = ReferenceEquals(player, game.Alice);
                var before = Total();
                puts.Add(new Put(game.Place(player, fixture, where), printed, yours, where, false));
                Holds($"{player.Name}'s {fixture} in {where}");
                if (Total() == before) still++;
                else raised++;
            }
        }
        raised.Should().BePositive($"{name}: something put raises its count");
        still.Should().BePositive($"{name}: something put is not counted");

        // A counted thing that leaves is no longer counted.
        for (var i = puts.Count - 1; i > 0; i--)
        {
            var gone = puts[i];
            if (gone.IsSource || hosts.Any(h => ReferenceEquals(h, gone.Card)) || gone.Card.Zone != gone.Zone) continue;
            var before = Total();
            game.Services.Zones.MoveCard(gone.Card, gone.Zone, ZoneType.Exile);
            puts.RemoveAt(i);
            Holds($"{gone.Row.Name} leaves");
            if (Total() < before) break;
        }

        // CR 109.5: "you" is the source's controller.
        source.ChangeController(players[1]);
        flipped = seats == 2;
        if (flipped) Holds("the other player controls the source");
        source.ChangeController(game.Alice);
        flipped = false;

        // CR 707.2: a copy of the source counts too.
        mark = triggers.PendingCount;
        var copy = TokenFactory.CreateCopies(source, game.Alice, 1, game.Services.Zones,
            auraEntry: aura ? AuraEntry.AttachedTo(second) : null).Single();
        triggers.Withdraw(triggers.QueuedSince(mark));
        if (members is null)
        {
            if (!aura) ((Permanent)copy).AttachTo(second);
            attachedTo.Add(second);
        }
        else sources = 2;
        puts.Add(put with { Card = (Card)copy, IsSource = false });
        Holds("a copy of the source is on the battlefield");
        game.Leave((Permanent)copy, ZoneType.Exile);
        puts.RemoveAt(puts.Count - 1);
        attachedTo.Remove(second);
        sources = 1;

        // CR 611.3b: the bonus ends with its source, and a creature it kept alive or killed is judged without it.
        game.Leave(source, ZoneType.Exile);
        foreach (var host in hosts)
        {
            (host.GetEffectivePower(), host.GetEffectiveToughness()).Should().Be((3, 5), $"{name} has left");
            foreach (var keyword in keywords) host.HasEffectiveKeyword(keyword).Should().BeFalse($"{name} has left");
        }
        await game.ResolveAsync();
    }

    /// <summary>A permanent to stock a board with for a creature whose count of the battlefield would leave it no
    /// toughness (CR 704.5f): the first fixture it counts; none for any other card.</summary>
    internal static (string Card, ZoneType Zone)? Fodder(string name)
    {
        // The engine's reader: the tests' registry reads an assembly, which would make every caller a guard.
        var row = EmbeddedCardRepository.Shared.GetByName(name);
        if (row is null) return null;
        var family = new Majik.Core.CardText.Families.CountedSizeFamily();
        var reading = PrintedLines.Of(row).Select(line => family.Read(row, line)).FirstOrDefault(read => read is not null);
        if (reading is null) return null;
        var (_, toughness) = Quantities(family.Define(reading)!.Value.Single());
        if (toughness.Value is not { } value || Printed(row.Toughness) > 0) return null;
        var leaves = Leaves(value).Where(leaf => ZoneOf(leaf) == ZoneType.Battlefield && leaf != Quantity.YourLife).ToList();
        foreach (var fixture in Fixtures.Concat(leaves.SelectMany(ExtraFixtures)).Distinct(StringComparer.Ordinal))
        {
            var printed = EmbeddedCardRepository.Shared.GetByName(fixture)!;
            var types = Types(printed).Types;
            if (types.Contains(CardType.Instant) || types.Contains(CardType.Sorcery)) continue;
            var put = new Put(null!, printed, true, ZoneType.Battlefield, false);
            if (leaves.Any(leaf => Count(leaf, [put], null) > 0)) return (fixture, ZoneType.Battlefield);
        }
        return null;
    }

    private static int Printed(string? star) => int.TryParse(star, out var n) ? n : 0;

    // CR 704.5f. Keep the printed size observable even if a different test effect sets the base to 1/1.
    internal static void BalanceLifePenalty(CardEntity row, Permanent permanent)
    {
        if (row.OracleText?.Contains(" gets -X/-X, where X is your life total", StringComparison.Ordinal) != true) return;
        permanent.Controller!.SetLifeTotal(1);
        permanent.Counters.Add(CounterType.PlusOnePlusOne, 1);
    }

    /// <summary>CR 611.3a, 613.4c. The triggered line may create tokens another printed line counts into the source's size.</summary>
    internal static (int Power, int Toughness) NewTokenBonus(Permanent source, IEnumerable<Permanent> newTokens)
    {
        if (EmbeddedCardRepository.Shared.GetByName(CardNames.Current(source).Display) is not { } row
            || row.OracleText?.Contains("for each ", StringComparison.Ordinal) != true) return default;
        var family = new Majik.Core.CardText.Families.SelfCountBonusFamily();
        var tokens = newTokens.Select(token => new Put(token, new CardEntity
        {
            Name = token.Name,
            TypeLine = string.Join(" ", token.CardTypes) + (token.Subtypes.Count == 0 ? "" : " — " + string.Join(" ", token.Subtypes)),
        }, token.Controller == source.Controller, ZoneType.Battlefield, OnSource: false)).ToArray();
        var power = 0;
        var toughness = 0;
        foreach (var line in PrintedLines.Of(row))
        {
            if (family.Read(row, line) is not { } reading || family.Define(reading) is not { } abilities) continue;
            var (p, t) = Quantities(abilities.Single());
            if (p.Value is { } pValue && CountsTokenOrSubtype(pValue)) power += p.Each * Count(pValue, tokens, source.Controller);
            if (t.Value is { } tValue && CountsTokenOrSubtype(tValue)) toughness += t.Each * Count(tValue, tokens, source.Controller);
        }
        return (power, toughness);

        static bool CountsTokenOrSubtype(Quantity amount) => FilterContains<ObjectFilter.IsAToken>(amount)
            || FilterContains<ObjectFilter.HasCardSubtype>(amount);
    }

    private static ((Quantity? Value, int Each) Power, (Quantity? Value, int Each) Toughness) Quantities(AbilityDef ability)
    {
        var (power, toughness) = ability switch
        {
            CountedPowerToughnessDef counted => (counted.Power, counted.Toughness),
            AbilityDef.Static { Effect.Parts: [LayerPart.PtModify { Delta: var delta }, ..] } => (delta.Power, delta.Toughness),
            _ => throw new NotSupportedException($"no counted game is made for {ability}"),
        };
        return (Factor(power), Factor(toughness));

        static (Quantity? Value, int Each) Factor(Quantity? quantity) => quantity switch
        {
            null => (null, 0),
            Quantity.Product(var value, var times) => (value, times),
            _ => (quantity, 1),
        };
    }

    // The counts inside "N plus ..." , "twice ..." and "... plus ..." (CR 107.1).
    private static IEnumerable<Quantity> Leaves(Quantity value) => value switch
    {
        Quantity.Sum(var a, var b) => Leaves(a).Concat(Leaves(b)),
        Quantity.Product(var factor, _) => Leaves(factor),
        Quantity.AtLeastZero(var inner) => Leaves(inner),
        Quantity.Constant => [],
        _ => [value],
    };

    private static ZoneType ZoneOf(Quantity count) => count switch
    {
        Quantity.CountOf { Selector: ZoneSelector selector } => selector.Zone,
        Quantity.GreatestManaValueOf { Selector: ZoneSelector selector } => selector.Zone,
        Quantity.CardTypesOf => ZoneType.Graveyard,
        _ => ZoneType.Battlefield,
    };

    // CR 109.3, 205: what is counted, from the printed card.
    private static int Count(Quantity quantity, IReadOnlyList<Put> puts, Player? you)
    {
        IEnumerable<Put> Among(Selector selector) => selector is ZoneSelector zone
            ? puts.Where(p => p.Zone == zone.Zone && Matches(zone.Filter, p, you))
            : throw new NotSupportedException($"no counted game is made for {selector}");

        if (quantity == Quantity.YourLife) return you!.LifeTotal;
        return quantity switch
        {
            Quantity.Constant number => number.Value,
            Quantity.Sum(var a, var b) => Count(a, puts, you) + Count(b, puts, you),
            Quantity.Product(var factor, var times) => Count(factor, puts, you) * times,
            Quantity.AtLeastZero(var inner) => Math.Max(0, Count(inner, puts, you)),
            Quantity.TotalManaValueOf(var selector) => Among(selector).Sum(p => p.Row.Cmc ?? 0),
            Quantity.GreatestManaValueOf(var selector) => Among(selector).Select(p => p.Row.Cmc ?? 0).DefaultIfEmpty().Max(),
            Quantity.CountOf(var selector) => Among(selector).Count(),
            Quantity.DistinctOf(var selector, Quantity.DistinctMeasure.Name) =>
                Among(selector).Select(p => p.Row.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            Quantity.DistinctOf(var selector, Quantity.DistinctMeasure.Color) =>
                Among(selector).SelectMany(p => new[] { 'W', 'U', 'B', 'R', 'G' }
                    .Where(color => p.Row.Colors.Contains($"\"{color}\"", StringComparison.Ordinal))).Distinct().Count(),
            Quantity.BasicLandTypesOf(var selector) => Among(selector).SelectMany(p => p.Subtypes)
                .Where(s => s is CardSubtype.Plains or CardSubtype.Island or CardSubtype.Swamp or CardSubtype.Mountain
                    or CardSubtype.Forest).Distinct().Count(),
            Quantity.CardTypesOf(var selector) => Among(selector).SelectMany(p => Types(p.Row).Types).Distinct().Count(),
            Quantity.PartyOfYou => Party(puts),
            _ => throw new NotSupportedException($"no counted game is made for {quantity}"),
        };
    }

    // CR 700.8: use each creature in at most one of the four roles.
    private static int Party(IEnumerable<Put> puts)
    {
        CardSubtype[] roles = [CardSubtype.Cleric, CardSubtype.Rogue, CardSubtype.Warrior, CardSubtype.Wizard];
        var assignments = new HashSet<uint> { 0 };
        foreach (var creature in puts.Where(p => p.Yours && p.Zone == ZoneType.Battlefield
            && Types(p.Row).Types.Contains(CardType.Creature)))
        {
            var changeling = creature.Row.ScryfallKeywords.Contains("Changeling", StringComparer.OrdinalIgnoreCase);
            var before = assignments.ToArray();
            for (var i = 0; i < roles.Length; i++)
            {
                var role = 1u << i;
                if (changeling || creature.Subtypes.Contains(roles[i]))
                    foreach (var filled in before.Where(filled => (filled & role) == 0))
                        assignments.Add(filled | role);
            }
        }
        return assignments.Max(System.Numerics.BitOperations.PopCount);
    }

    internal static bool Matches(ObjectFilter filter, Put put, Player? you) => filter switch
    {
        ObjectFilter.And(var a, var b) => Matches(a, put, you) && Matches(b, put, you),
        ObjectFilter.Or(var a, var b) => Matches(a, put, you) || Matches(b, put, you),
        ObjectFilter.Not(var inner) => !Matches(inner, put, you),
        ObjectFilter.AnyObject => true,
        ObjectFilter.HasCardType(var type) => Types(put.Row).Types.Contains(type),
        // CR 702.73a: a changeling has every creature type, and no fixture here is one.
        ObjectFilter.HasCardSubtype(var subtype) => put.Subtypes.Contains(subtype),
        ObjectFilter.IsHistoricObject => PrintedHistoric(put.Row),
        ObjectFilter.HasCardSupertype(var supertype) => Types(put.Row).Supertypes.Contains(supertype),
        ObjectFilter.HasColor(var color) => (put.Row.ManaCost ?? "").Contains($"{{{Letter(color)}}}", StringComparison.Ordinal),
        ObjectFilter.ControlledByYou or ObjectFilter.OwnedByTheController => put.Yours,
        ObjectFilter.ControlledByAnOpponent => put.Card is null ? !put.Yours : you is not null
            && (put.Zone == ZoneType.Graveyard ? put.Card.Owner : put.Card.Controller) is { IsInGame: true } other
            && ContextOpponents.AreOpposed(you, other),
        ObjectFilter.HasName(var name) => put.Row.Name == name,
        ObjectFilter.WithKeyword(var keyword) => string.Equals(put.GrantedKeyword, keyword, StringComparison.OrdinalIgnoreCase)
            || put.Row.ScryfallKeywords.Contains(keyword, StringComparer.OrdinalIgnoreCase),
        ObjectFilter.WithCounters(var counter, var atLeast) => counter is { } kind
            && put.Card is Permanent counted && counted.Counters.Count(kind) >= atLeast,
        ObjectFilter.NotTheSource => !put.IsSource,
        ObjectFilter.IsAToken => put.Card is Permanent { IsToken: true },
        ObjectFilter.IsTappedNow => put.Card is Permanent { IsTapped: true },
        ObjectFilter.IsTransformed => put.Card?.MdfcState?.IsBackFace == true,
        ObjectFilter.IsModified => put.Card is Permanent modified && (modified.Counters.HasAny
            || modified.Attachments.Any(attached => attached.Subtypes.Contains(CardSubtype.Equipment)
                || attached.Subtypes.Contains(CardSubtype.Aura) && attached.Controller == modified.Controller)),
        ObjectFilter.IsAttachedToTheSource => put.OnSource,
        _ when filter == ObjectFilter.OwnedByYou => put.Yours,
        _ => throw new NotSupportedException($"no counted game is made for the term {filter}"),
    };

    private static bool PrintedHistoric(CardEntity row)
    {
        var (types, subtypes, supertypes) = Types(row);
        return types.Contains(CardType.Artifact) || subtypes.Contains(CardSubtype.Saga)
            || supertypes.Contains(CardSupertype.Legendary);
    }

    private static char Letter(ManaColor color) => color switch
    {
        ManaColor.White => 'W', ManaColor.Blue => 'U', ManaColor.Black => 'B', ManaColor.Red => 'R', ManaColor.Green => 'G',
        _ => throw new NotSupportedException(color.ToString()),
    };

    private static (IReadOnlyList<CardType> Types, IReadOnlyList<CardSubtype> Subtypes, IReadOnlyList<CardSupertype> Supertypes)
        Types(CardEntity row)
    {
        var line = TypeLineParser.Parse(row.TypeLine);
        return ([.. line.Types], [.. line.Subtypes], [.. line.Supertypes]);
    }

    // A card with no rules text of each subtype the count names that no fixture has.
    private static bool FilterContains<T>(Quantity count) where T : ObjectFilter =>
        count is Quantity.CountOf { Selector: ZoneSelector zone } && Contains<T>(zone.Filter);

    private static bool Contains<T>(ObjectFilter filter) where T : ObjectFilter => filter switch
    {
        T => true,
        ObjectFilter.And(var a, var b) => Contains<T>(a) || Contains<T>(b),
        ObjectFilter.Or(var a, var b) => Contains<T>(a) || Contains<T>(b),
        ObjectFilter.Not(var inner) => Contains<T>(inner),
        _ => false,
    };

    private static IEnumerable<string> ExtraFixtures(Quantity count)
    {
        if (count is Quantity.PartyOfYou)
            return ["Universal Automaton", "Expedition Healer", "Merfolk Windrobber", "Expedition Champion", "Prodigal Sorcerer"];
        var names = new List<string>();
        if (count is Quantity.CountOf { Selector: ZoneSelector zone }) Collect(zone.Filter);
        if (FilterContains<ObjectFilter.IsAToken>(count)) return names;
        var named = SubtypesOf(count).Except(Fixtures.SelectMany(f => Types(EmbeddedCardRepository.Shared.GetByName(f)!).Subtypes));
        return names.Concat(named.Select(subtype => EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.Layout == "normal" && Types(row).Subtypes.Contains(subtype))
            .OrderBy(row => !string.IsNullOrEmpty(row.OracleText)).ThenBy(row => row.Name, StringComparer.Ordinal)
            .Select(row => row.Name).FirstOrDefault()
            ?? throw new NotSupportedException($"no card has the subtype {subtype}")));

        void Collect(ObjectFilter filter)
        {
            switch (filter)
            {
                case ObjectFilter.And(var a, var b): Collect(a); Collect(b); break;
                case ObjectFilter.Or(var a, var b): Collect(a); Collect(b); break;
                case ObjectFilter.Not(var inner): Collect(inner); break;
                case ObjectFilter.HasName(var name): names.Add(name); break;
            }
        }
    }

    private static IEnumerable<CardSubtype> SubtypesOf(Quantity count) =>
        count is Quantity.CountOf { Selector: ZoneSelector zone } ? SubtypesOfFilter(zone.Filter) : [];

    private static IEnumerable<string> KeywordsIn(Selector selector) =>
        selector is ZoneSelector { Zone: ZoneType.Battlefield } zone ? InFilter(zone.Filter) : [];

    private static IEnumerable<string> InFilter(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var a, var b) => InFilter(a).Concat(InFilter(b)),
        ObjectFilter.Or(var a, var b) => InFilter(a).Concat(InFilter(b)),
        ObjectFilter.WithKeyword(var keyword) => [keyword],
        _ => [],
    };

    private static IEnumerable<CardSubtype> SubtypesOfFilter(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var a, var b) => SubtypesOfFilter(a).Concat(SubtypesOfFilter(b)),
        ObjectFilter.Or(var a, var b) => SubtypesOfFilter(a).Concat(SubtypesOfFilter(b)),
        ObjectFilter.HasCardSubtype(var subtype) => [subtype],
        _ => [],
    };
}
