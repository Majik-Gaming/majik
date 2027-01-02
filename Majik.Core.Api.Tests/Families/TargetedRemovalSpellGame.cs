using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of <see cref="TargetedRemovalSpellFamily"/>. Every seat has the same board of unlike permanents, one of each
/// seat's creatures attacks or blocks when the spell is an instant, and each permanent that is picked has a regeneration
/// shield. The spell may choose exactly the permanents its printed words name (<see cref="Words"/>, read here apart from
/// the engine's reader), and what it destroys or exiles is that permanent and no other (CR 115.1, 608.2b, 701.8, 701.13).
/// </summary>
internal static class TargetedRemovalSpellGame
{
    private static readonly string[] Cards =
    [
        "Grizzly Bears", "Hill Giant", "Serra Angel", "Walking Corpse", "Air Elemental", "Watchwolf", "Ornithopter",
        "Llanowar Elves", "Merfolk of the Pearl Trident", "Isamaru, Hound of Konda", "Wall of Stone", "Selfless Spirit",
        "Glorious Anthem", "Mind Stone", "Forest", "Seat of the Synod", "Smuggler's Copter", "Jace Beleren", "Borg Scout Sphere", "Youthful Knight", "Wall of Wood",
    ];

    internal static readonly string[] Deck = ScenarioKit.Library;

    private static TargetedRemovalSpellFamily Family =>
        (TargetedRemovalSpellFamily)FamilyRegistry.LineFamily(TargetedRemovalSpellFamily.FamilyName);

    /// <summary>The permanents, the same on every seat, and the combat an instant is cast in.</summary>
    internal static async Task Board(TestGame game, Player you, bool combat, bool recent = false,
        bool casterAttacks = false, bool snowLands = false)
    {
        foreach (var player in game.Players)
        {
            foreach (var name in Cards)
            {
                if (name == "Jace Beleren" || recent && name == "Merfolk of the Pearl Trident") await game.EnterAsync(player, name);
                else game.Place(player, name);
            }
            if (snowLands)
            {
                game.Place(player, "Snow-Covered Forest");
                game.Place(player, "Snow-Covered Island");
            }
            var bears = Find(game, player, "Grizzly Bears");
            var aura = (Permanent)game.Place(player, "Holy Strength");
            aura.AttachTo(Find(game, player, "Hill Giant"));
            Find(game, player, "Walking Corpse").Tap();
            using (game.Game.EnterScope()) TokenFactory.CreateCopies(bears, player, 1, game.Services.Zones);
        }
        await game.ResolveAsync();
        if (!combat) return;
        var foe = game.Players.First(p => !ReferenceEquals(p, you));
        var (attacker, defender) = casterAttacks ? (you, foe) : (foe, you);
        game.SetTurn(attacker, StepStateType.DeclareBlockers);
        using var scope = game.Game.EnterScope();
        var (flier, walker) = (Find(game, attacker, "Serra Angel"), Find(game, attacker, "Grizzly Bears"));
        // A second small attacker, so that a copy has another creature to take among those with little power.
        var scout = Find(game, attacker, "Llanowar Elves");
        LiveAttack.Declare(attacker, defender, flier, walker, scout);
        LiveAttack.Block(Find(game, defender, "Air Elemental"), flier);
        LiveAttack.Block(Find(game, defender, "Llanowar Elves"), walker);
    }

    private static Permanent Find(TestGame game, Player player, string name) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().First(p => p.Name == name);

    private static IReadOnlyList<Permanent> Permanents(TestGame game) =>
        [.. game.Players.SelectMany(p => p.Zones.Battlefield.GetCards().OfType<Permanent>())];

    internal static Guid Id(Permanent permanent) => permanent.InstanceId;

    /// <summary>What the printed target words name, among the permanents there are.</summary>
    internal const int ComparisonX = 2;

    internal static bool UsesComparisonX(string words) =>
        Regex.IsMatch(words, @" with (?:mana value|power|toughness) (?:(?:less|greater) than )?X\b");

    internal static IReadOnlyList<Permanent> Named(TestGame game, Player you, string words)
    {
        if (UsesComparisonX(words)) words = words.Replace(" X", $" {ComparisonX}", StringComparison.Ordinal);
        return [.. Permanents(game).Where(p => Words(words, p, you))];
    }

    /// <summary>How many permanents the games pick for the words: as many as they allow, two for "any number".</summary>
    internal static int Picks(string words) => words.StartsWith("target ", StringComparison.Ordinal) ? 1
        : words.StartsWith("six ", StringComparison.Ordinal) ? 6
        : words.StartsWith("three ", StringComparison.Ordinal) || words.StartsWith("up to three ", StringComparison.Ordinal) ? 3 : 2;

    // "two target creatures", "any number of target creatures": each permanent picked is one the singular words name.
    private static string Singular(string words) =>
        Regex.Match(words, @"^(X |two |three |six |up to two |up to three |any number of )target (?<nouns>[a-z/ ]+)$") is { Success: true } m
            ? "target " + Regex.Replace(m.Groups["nouns"].Value.Replace(" and/or ", " or ", StringComparison.Ordinal),
                @"\b([a-z]+)s\b", "$1")
            : words;

    // The words read as a person reads them: the closing qualifiers, then nouns joined by "or", an adjective before "or"
    // sharing the noun that follows it.
    private static bool Words(string words, Permanent p, Player you)
    {
        var text = Singular(words)["target ".Length..];
        for (var more = true; more;)
        {
            more = false;
            if (Take(ref text, " that entered this turn") || Take(ref text, " that entered the battlefield this turn"))
            {
                if (p.Controller?.Game?.Services.TurnState.DidEnterThisTurn(p) != true) return false;
                more = true;
            }
            else if (Take(ref text, " you don't control") || Take(ref text, " an opponent controls"))
            {
                if (ReferenceEquals(p.Controller, you)) return false;
                more = true;
            }
            else if (Take(ref text, " you own"))
            {
                if (!ReferenceEquals(p.Owner, you)) return false;
                more = true;
            }
            else if (Take(ref text, " with flying"))
            {
                if (!p.HasEffectiveKeyword("flying")) return false;
                more = true;
            }
            else if (Take(ref text, " without flying"))
            {
                if (p.HasEffectiveKeyword("flying")) return false;
                more = true;
            }
            else if (Regex.Match(text, @" with (mana value|power or toughness|power|toughness) (?:(less|greater) than )?(\d+)( or greater| or less)?$") is { Success: true } m)
            {
                text = text[..m.Index];
                var n = int.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
                var stat = m.Groups[1].Value;
                if (stat != "mana value" && !p.HasType(CardType.Creature)) return false;
                // "with power or toughness 4 or greater" asks each of the two; either one is enough.
                IEnumerable<int> actual = stat switch
                {
                    "mana value" => [p.GetEffectiveManaValue()],
                    "power" => [p.GetEffectivePower()],
                    "toughness" => [p.GetEffectiveToughness()],
                    _ => [p.GetEffectivePower(), p.GetEffectiveToughness()],
                };
                if (!actual.Any(value => (m.Groups[2].Value, m.Groups[4].Value) switch
                {
                    ("greater", _) => value > n,
                    ("less", _) => value < n,
                    (_, " or greater") => value >= n,
                    (_, " or less") => value <= n,
                    _ => value == n,
                }))
                    return false;
                more = true;
            }
        }

        // "nonartifact, nonblack creature" is one noun with two adjectives; "artifact, enchantment, or land" is three nouns.
        text = Regex.Replace(text, @"\b(non\w+), (?=non)", "$1 ");
        var parts = Regex.Split(text, ", or |, | or ");
        var noun = "";
        var any = false;
        for (var i = parts.Length - 1; i >= 0; i--)
        {
            var tokens = parts[i].Split(' ').ToList();
            if (IsNoun(tokens[^1])) noun = tokens[^1];
            else if (noun.Length > 0) tokens.Add(noun);
            any |= tokens.All(t => Is(t, p));
        }
        return any;
    }

    private static bool Take(ref string text, string suffix)
    {
        if (!text.EndsWith(suffix, StringComparison.Ordinal)) return false;
        text = text[..^suffix.Length];
        return true;
    }

    private static bool IsNoun(string word) => word is "artifact" or "creature" or "enchantment" or "land" or "planeswalker"
        or "permanent" || char.IsUpper(word[0]);

    private static bool Is(string word, Permanent p)
    {
        if (word == "permanent") return true;
        if (Enum.TryParse<CardType>(word, true, out var type)) return p.HasType(type);
        if (char.IsUpper(word[0])) return p.HasSubtype(Enum.Parse<CardSubtype>(word));
        var colors = CardColors.GetColors(p);
        switch (word)
        {
            case "white" or "blue" or "black" or "red" or "green": return colors.Contains(Enum.Parse<ManaColor>(word, true));
            case "multicolored": return colors.Count > 1;
            case "monocolored": return colors.Count == 1;
            case "legendary": return p.HasSupertype(CardSupertype.Legendary);
            case "snow": return p.HasSupertype(CardSupertype.Snow);
            case "tapped": return p.IsTapped;
            case "untapped": return !p.IsTapped;
            case "attacking": return p.IsAttacking();
            case "blocked": return p.IsBlocked();
            case "blocking": return p.IsBlocking();
            case "enchanted": return p.Attachments.Any(a => a.HasSubtype(CardSubtype.Aura));
            case "nontoken": return !p.IsToken;
            case "nonlegendary": return !p.HasSupertype(CardSupertype.Legendary);
            case "basic": return p.HasSupertype(CardSupertype.Basic);
        }
        if (word.StartsWith("non-", StringComparison.Ordinal)) return !p.HasSubtype(Enum.Parse<CardSubtype>(word[4..]));
        if (word.StartsWith("non", StringComparison.Ordinal)) return !Is(word[3..], p);
        throw new InvalidOperationException($"The games do not read \"{word}\".");
    }

    /// <summary>The verb, the words and whether it may be regenerated, of a reading.</summary>
    internal static (bool Destroys, string Words, bool NoRegeneration) Parts(LineReading reading)
    {
        var parts = reading.Parameters.Split(';');
        return (parts[0] == TargetedRemovalSpellFamily.Destroys, parts[1].Replace(" &", ",", StringComparison.Ordinal),
            parts.Length > 2 && parts[2] == "no-regeneration");
    }

    /// <summary>The mana value the destroyed permanent may have at most, of a reading that names one.</summary>
    internal static int? AtMost(LineReading reading) =>
        reading.Parameters.Split(';') is [_, _, var term] && term.StartsWith("at-most=", StringComparison.Ordinal)
            ? int.Parse(term["at-most=".Length..], System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>Of the offered permanents, the one the games aim at: for a bound, the largest within it.</summary>
    internal static Permanent Aim(LineReading reading, IReadOnlyList<Permanent> offered, Player you) =>
        AtMost(reading) is not { } most ? Pick(offered, you)
            : Pick([.. offered.Where(p => p.GetEffectiveManaValue() <= most).OrderByDescending(p => p.GetEffectiveManaValue())], you);

    /// <summary>The permanent went where the instruction sends it, or a regeneration shield kept it (CR 701.19a, 701.19c).</summary>
    internal static void Removed(TestGame game, Permanent picked, LineReading reading, int shields = 1)
    {
        var (destroys, _, noRegeneration) = Parts(reading);
        // CR 608.2c: the condition about the destroyed permanent's mana value, asked as the spell resolves.
        if (AtMost(reading) is { } most && picked.GetEffectiveManaValue() > most)
        {
            picked.Zone.Should().Be(ZoneType.Battlefield, $"{picked.Name} is beyond the bound of \"{reading.Parameters}\"");
            picked.RegenerationShieldCount.Should().Be(shields, $"{picked.Name} was not destroyed at all");
            return;
        }
        var expected = !destroys ? ZoneType.Exile : noRegeneration ? ZoneType.Graveyard : ZoneType.Battlefield;
        if (picked.IsToken && expected != ZoneType.Battlefield)
        {
            picked.Zone.Should().NotBe(ZoneType.Battlefield, "a token leaves and ceases to exist (CR 111.7)");
            return;
        }
        picked.Zone.Should().Be(expected, $"{picked.Name} was the target of \"{reading.Parameters}\"");
        if (expected != ZoneType.Battlefield) return;
        // That it stayed shows nothing by itself: the destruction used a shield up and tapped it (CR 701.19a).
        picked.RegenerationShieldCount.Should().BeLessThan(shields, $"{picked.Name} was destroyed, so it regenerated");
        picked.IsTapped.Should().BeTrue($"{picked.Name} regenerated");
    }

    private static LineReading ReadingOf(string name) =>
        Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Which.Reading;

    internal static bool AnnouncesExactCount(string words) => words.StartsWith("X target ", StringComparison.Ordinal);

    internal static void Pay(TestGame game, Player caster, CardEntity row, string words, int count, string additional = "",
        int? fullPool = null)
    {
        var cost = row.ManaCost;
        if (AnnouncesExactCount(words) || UsesComparisonX(words))
        {
            var x = UsesComparisonX(words) ? ComparisonX : count;
            game.Script(caster).QueueX(x);
            cost = ManaCost.Parse(cost ?? "").WithX(x).ToString();
        }
        game.AddMana(caster, SpellLines.Mana(cost) + additional);
        foreach (var price in NamedCardFactory.DeclaredDefinitionOf(row.Name)?.Faces[0].Abilities.OfType<CostModifierDef>() ?? [])
        {
            if (price is not { Operation: CostOperation.Increase, Targets: { } tax }) continue;
            var times = tax.Beyond is { } free ? Math.Max(0, (fullPool ?? count) - free) : 1;
            var pips = price.Pips;
            game.AddMana(caster, ManaCost.Zero.WithPlainPips(price.Generic, pips.White, pips.Blue, pips.Black, pips.Red, pips.Green)
                .TimesFixed(times).ToBraceString());
        }
    }

    // "sacrifice a creature or pay {3}{B}": the mana that pays instead.
    private static string OtherMana(CardEntity row) =>
        Regex.Match(row.OracleText!, @"sacrifice a creature or pay (?<mana>(\{[^}]+\})+)") is { Success: true } m
            ? SpellLines.Mana(m.Groups["mana"].Value) : "";

    /// <summary>A permanent of a foe's where one is named, else any of them.</summary>
    internal static Permanent Pick(IReadOnlyList<Permanent> offered, Player you) =>
        offered.FirstOrDefault(p => !ReferenceEquals(p.Controller, you)) ?? offered[0];

    internal static async Task Plays(string name, Variant variant)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = ReadingOf(name);
        using var game = Table.New(variant, Deck);
        var table = Table.Of(game);
        var (you, owner) = (table.You, table.Owner);
        var instant = LineText.IsA(row, "Instant");
        game.SetTurn(variant == Variant.Copy ? owner : you);
        var words = Parts(reading).Words;
        await Board(game, variant == Variant.Copy ? owner : you, instant, EntryHistoryPhrase.HasRelativeClause(words),
            snowLands: words.Contains("snow land", StringComparison.Ordinal));

        var caster = variant == Variant.Copy ? owner : you;
        var payment = ScenarioKit.SupplyPrintedCastCosts(game, caster, row);
        var named = Named(game, caster, words);
        named.Should().NotBeEmpty($"the board has something \"{words}\" names");
        var picked = Aim(reading, named, caster);
        List<Permanent> targets = [picked, .. named.Where(p => p != picked).Take(Picks(words) - 1)];
        // CR 707.10: the copy and the original each destroy what they both target.
        var shields = variant == Variant.Copy && targets.Count > 1 ? 2 : 1;
        foreach (var target in targets)
            for (var i = 0; i < shields; i++) target.AddRegenerationShield();
        var untouched = Permanents(game).Where(p => !targets.Contains(p)).ToList();

        Card spell;
        if (!ReferenceEquals(owner, you) && variant != Variant.Copy)
        {
            // CR 108.3, 109.5: another player's card, cast from where it may be, is a spell its caster controls.
            spell = game.Place(owner, name, ZoneType.Exile);
            ExilePlayPermission.Grant(spell, you, PermittedCastPrice.ItsManaCost);
            Pay(game, you, row, words, targets.Count, fullPool: named.Count);
            var way = PlayPermissions.Casts(you, game.Players, game.Alice, 1).Single(w => w.Card == spell).Cost;
            game.Script(you).QueueTargets([.. targets]);
            (await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue($"{name} is cast");
        }
        else
        {
            spell = game.Place(caster, name, ZoneType.Hand);
            Pay(game, caster, row, words, targets.Count, fullPool: named.Count);
            game.Script(caster).QueueTargets([.. targets]);
            (await game.CastAsync(caster, spell)).Should()
                .BeTrue($"{name} is cast ({CardImplementation.RefusalOf(spell)?.Reason})");
        }

        if (payment is not null) payment.Zone.Should().Be(ZoneType.Graveyard);
        var asked = game.Script(caster).TargetRequestsSeen.Should().ContainSingle().Subject;
        asked.LegalCandidates.OfType<Permanent>().Select(Id).Should()
            .BeEquivalentTo(named.Select(Id), $"these are what \"{words}\" names");
        // CR 601.2c: exactly the printed number, or from none up to it.
        var anyNumber = words.StartsWith("any number ", StringComparison.Ordinal);
        asked.MinTargets.Should().Be(anyNumber || words.StartsWith("up to ", StringComparison.Ordinal) ? 0 : Picks(words), $"\"{words}\"");
        if (anyNumber) asked.MaxTargets.Should().BeGreaterThanOrEqualTo(named.Count, $"\"{words}\"");
        else asked.MaxTargets.Should().Be(Picks(words), $"\"{words}\"");

        if (variant == Variant.Copy)
        {
            // CR 707.10, 707.10c: the copier chooses a new target among what the words name for them.
            var theirs = Named(game, you, words);
            var others = theirs.Where(p => !targets.Contains(p)).Take(targets.Count).ToList();
            var second = others[0];
            foreach (var other in others) other.AddRegenerationShield();
            var original = game.Services.Stack.GetAll().Single();
            var copier = game.Place(you, ScenarioKit.SpellCopier, ZoneType.Hand);
            game.AddMana(you, "RR");
            game.Script(you).QueueTargets([original]);
            // The copy asks for a new target one at a time (CR 707.10c).
            foreach (var other in others) game.Script(you).QueueTargets([other]);
            // Where the board has fewer other victims than targets, the copy keeps the rest (CR 707.10c).
            foreach (var kept in targets.Skip(others.Count)) game.Script(you).QueueTargets([kept]);
            (await game.CastAsync(you, copier)).Should().BeTrue("the spell is copied");
            await game.ResolveAsync();
            foreach (var other in others) Removed(game, other, reading);
            foreach (var target in targets) Removed(game, target, reading, shields);
            foreach (var other in others) untouched.Remove(other);
        }
        else
        {
            await game.ResolveAsync();
            foreach (var target in targets) Removed(game, target, reading);
        }

        spell.Zone.Should().Be(ZoneType.Graveyard, "a finished instant or sorcery goes to its owner's graveyard (CR 608.2n)");
        // An Aura whose creature left goes to the graveyard (CR 704.5m); nothing else does, but what another line of the
        // card sacrificed to pay for it (CR 118.8).
        var gone = untouched.Where(p => p != payment && p.Zone != ZoneType.Battlefield && !p.HasSubtype(CardSubtype.Aura)).ToList();
        gone.Should().HaveCount(payment is null && MaySacrificeForMana(row) ? 1 : 0);
    }

    private static bool MaySacrificeForMana(CardEntity row) =>
        AdditionalCostSentence.Find(row.OracleText)?.StartsWith("sacrifice a creature or pay ", StringComparison.Ordinal) == true;

    /// <summary>CR 608.2b, 701.6a, 400.7: a countered spell removes nothing; a target that left and came back is a new object
    /// the spell does not remove.</summary>
    internal static async Task CounteredAndBlinked(string name, Variant variant)
    {
        _ = variant;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var reading = ReadingOf(name);
        using var game = Table.New(Variant.Plain, Deck);
        var (you, foe) = (game.Alice, game.Bob);
        game.SetTurn(you);
        var words = Parts(reading).Words;
        await Board(game, you, LineText.IsA(row, "Instant"), EntryHistoryPhrase.HasRelativeClause(words),
            snowLands: words.Contains("snow land", StringComparison.Ordinal));
        var named = Named(game, you, words);
        var picked = Pick(named, you);
        List<Permanent> targets = [picked, .. named.Where(p => p != picked).Take(Picks(words) - 1)];
        var spell = game.Place(you, name, ZoneType.Hand);
        // CR 101.2: a spell that can't be countered has no countered case.
        if (!row.OracleText!.Contains("can't be countered", StringComparison.Ordinal))
        {
            var payment = ScenarioKit.SupplyPrintedCastCosts(game, you, row);
            var before = Permanents(game);
            Pay(game, you, row, words, targets.Count, OtherMana(row));
            game.Script(you).QueueTargets([.. targets]);
            (await game.CastAsync(you, spell)).Should().BeTrue();
            await ScenarioKit.Cast(game, foe, "Counterspell", "UU", game.Services.Stack.GetAll().Single());
            await game.ResolveAsync();
            // CR 601.2h, 701.6a: what a cost sacrificed stays paid; the countered spell removes nothing.
            var left = Permanents(game);
            left.Select(Id).Should().BeSubsetOf(before.Select(Id));
            (before.Count - left.Count).Should().BeLessThanOrEqualTo(
                payment is not null || MaySacrificeForMana(row) ? 1 : 0, "a countered spell does not resolve");
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spell, ZoneType.Graveyard, ZoneType.Hand, you);
        }

        ScenarioKit.SupplyPrintedCastCosts(game, you, row);
        Pay(game, you, row, words, targets.Count, OtherMana(row));
        game.Script(you).QueueTargets([.. targets]);
        (await game.CastAsync(you, spell)).Should().BeTrue();
        var card = (Card)picked;
        var controller = card.Controller!;
        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);
            if (!picked.IsToken) game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, controller);
        }
        // CR 608.2b: of several targets, the ones that stayed are still removed.
        var others = Permanents(game).Where(p => p == picked || !targets.Contains(p)).ToList();
        await game.ResolveAsync();
        Permanents(game).Where(p => !p.HasSubtype(CardSubtype.Aura)).Select(Id).Should()
            .BeEquivalentTo(others.Where(p => !p.HasSubtype(CardSubtype.Aura)).Select(Id), "the new object was never the target (CR 400.7)");
    }
}
