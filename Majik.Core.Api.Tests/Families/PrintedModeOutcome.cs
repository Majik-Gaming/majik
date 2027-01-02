using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// What a mode's printed words do to the table of <see cref="ModalSpellInAGameTests"/>, worked out from the words and the
/// facts printed on the table's cards, never from the engine's reading of them. Many families that read a mode prove each
/// of their cards one by one, so that they read the mode proves nothing of its words: this does. It says which objects the
/// words may target (CR 115.1, 601.2c) and how the table looks afterwards. Words it does not know fail.
/// </summary>
internal sealed partial class PrintedModeOutcome
{
    internal const int AnnouncedX = 2;

    private sealed record Printed(string[] Types, string Color, int Power, int Toughness, int ManaValue, bool Flying = false);

    private static readonly Dictionary<string, Printed> Table = new(StringComparer.Ordinal)
    {
        ["Grizzly Bears"] = new(["creature", "Bear"], "green", 2, 2, 2),
        ["Isamaru, Hound of Konda"] = new(["creature", "Dog"], "white", 2, 2, 1),
        ["Wind Drake"] = new(["creature", "Drake"], "blue", 2, 2, 3, Flying: true),
        ["Craw Wurm"] = new(["creature", "Wurm"], "green", 6, 4, 6),
        ["Shivan Dragon"] = new(["creature", "Dragon"], "red", 5, 5, 6, Flying: true),
        ["Walking Corpse"] = new(["creature", "Zombie"], "black", 2, 2, 2),
        ["Child of Night"] = new(["creature", "Vampire"], "black", 2, 1, 2),
        ["Wall of Wood"] = new(["creature", "Wall"], "green", 0, 3, 1),
        ["Swab Goblin"] = new(["creature", "Goblin", "Pirate"], "red", 2, 2, 2),
        ["Ornithopter"] = new(["artifact", "creature", "Thopter"], "", 0, 2, 0, Flying: true),
        ["Glorious Anthem"] = new(["enchantment"], "white", 0, 0, 3),
        ["Pacifism"] = new(["enchantment", "Aura"], "white", 0, 0, 2),
        ["Jace Beleren"] = new(["planeswalker", "Jace"], "blue", 0, 0, 3),
        ["Sky Skiff"] = new(["artifact", "Vehicle"], "", 2, 3, 2, Flying: true),
        ["Soul Warden"] = new(["creature", "Human", "Cleric"], "white", 1, 1, 1),
        ["Dreamstone Hedron"] = new(["artifact"], "", 0, 0, 6),
        ["Drogskol Shieldmate"] = new(["creature", "Spirit", "Soldier"], "white", 2, 3, 3),
        ["Hill Giant"] = new(["creature", "Giant"], "red", 3, 3, 4),
        ["Lightning Bolt"] = new(["instant"], "red", 0, 0, 1),
        ["Divination"] = new(["sorcery"], "blue", 0, 0, 3),
        ["Forest"] = new(["land", "basic"], "", 0, 0, 0),
        ["Karakas"] = new(["land", "legendary"], "", 0, 0, 0),
        ["Dryad Arbor"] = new(["land", "creature", "Forest", "Dryad"], "green", 1, 1, 0),
        ["Soldier Token"] = new(["creature", "Soldier"], "", 2, 2, 0),
        ["Shock"] = new(["instant"], "red", 0, 0, 1),
        ["Lightning Helix"] = new(["instant"], "red white", 0, 0, 2),
        ["Howling Mine"] = new(["artifact"], "", 0, 0, 2),
        ["Opt"] = new(["instant"], "blue", 0, 0, 1),
        ["Watchwolf"] = new(["creature", "Wolf"], "green white", 3, 3, 2),
        ["Sphere of Resistance"] = new(["artifact"], "", 0, 0, 2),
        ["Bonesplitter"] = new(["artifact", "Equipment"], "", 0, 0, 1),
        ["Silvercoat Lion"] = new(["creature", "Cat"], "white", 2, 2, 2),
        ["Elite Vanguard"] = new(["creature", "Human", "Soldier"], "white", 2, 1, 1),
        [CounterAbilityGame.DrawSource] = new(["creature", "Elf", "Shaman"], "green", 1, 1, 2),
        ["A.I.M. Bot"] = new(["artifact", "creature", "Robot", "Villain"], "blue", 2, 2, 3),
        ["Agent Maria Hill"] = new(["creature", "Human", "Spy", "Hero"], "white", 1, 1, 1),
    };

    // One object of the table, and what the words have done to it.
    private sealed class Row(string name, Printed facts, Player owner, ZoneType zone, object? live)
    {
        public string Name => name;
        public Printed Facts => facts;
        public Player Owner => owner;
        public object? Live => live;
        public ZoneType Zone = zone;
        // Where it was as the spell was cast: every target is chosen before the first instruction (CR 601.2c).
        public readonly ZoneType Announced = zone;
        public int Power, Toughness, Damage, Plus, Loyalty;
        public readonly bool InitiallyTapped = live is Permanent { IsTapped: true };
        public bool Tapped, Attacking, Blocking, Shielded, Switched;
        public List<string> Keywords = [];
        public string Token = "";

        public bool Is(string type) => facts.Types.Contains(type, StringComparer.Ordinal);
    }

    private readonly TestGame _game;
    private readonly List<Row> _rows = [];
    private readonly Dictionary<Player, int> _life = [];
    private readonly Dictionary<Player, int> _library = [];
    private readonly List<string> _words = [];
    private readonly List<Action<int>> _damageShields = [];
    private readonly List<(Card Card, ObjectRef Original)> _blinked = [];
    private readonly string _card;
    private readonly Dictionary<Player, int> _discards = [];

    private PrintedModeOutcome(TestGame game, string card, ICard spell)
    {
        (_game, _card) = (game, card);
        foreach (var player in game.Players)
        {
            (_life[player], _library[player]) = (player.LifeTotal, player.Zones.Library.Count);
            foreach (var zone in new[] { ZoneType.Battlefield, ZoneType.Hand, ZoneType.Graveyard, ZoneType.Exile, ZoneType.Command })
                foreach (var held in player.Zones.GetZone(zone).GetCards().Where(held => !ReferenceEquals(held, spell)))
                    _rows.Add(new Row(held.Name, Table[held.Name], player, zone, held)
                    {
                        Keywords = zone != ZoneType.Battlefield ? []
                            : held.Name == "Child of Night" ? ["lifelink"] : Table[held.Name].Flying ? ["flying"] : [],
                        Tapped = held is Permanent { IsTapped: true },
                        Token = held is Permanent { IsToken: true } ? "[colorless creature Soldier]" : "",
                        Attacking = game.Game.Combat?.Attacks.Any(attack => attack.Attacker == ((held as Permanent)?.Ref)) == true,
                        Blocking = held is Permanent blocker && game.Game.Combat?.IsBlocking(blocker) == true,
                        Loyalty = held is Permanent walker ? walker.Counters.Count(CounterType.Loyalty) : 0,
                        Plus = held is Permanent permanent ? permanent.Counters.Count(CounterType.PlusOnePlusOne) : 0,
                    });
        }
    }

    internal sealed record Instruction(string Words, IReadOnlyList<object> Picks, IReadOnlyList<IReadOnlyList<object>> Offered);

    /// <summary>The outcome of the printed instructions in order (CR 608.2c). State-based actions follow them all.</summary>
    internal static PrintedModeOutcome Of(TestGame game, string card, ICard spell, IReadOnlyList<Instruction> instructions)
    {
        var outcome = new PrintedModeOutcome(game, card, spell);
        foreach (var instruction in instructions)
        {
            var bare = Reminder().Replace(instruction.Words, "").Replace(card, "~", StringComparison.Ordinal).Trim();
            outcome._words.Add(bare);
            outcome.Follow(bare, instruction.Picks, instruction.Offered);
        }
        outcome.Settle();
        return outcome;
    }

    // ---- the words ----

    [GeneratedRegex(@"\s*\([^)]*\)")]
    private static partial Regex Reminder();

    [GeneratedRegex(@"^(?<verb>Destroy|Exile|Return) (?:(?<upto>up to two|one or two) )?target (?<what>.+?)(?: and target (?<second>.+?))?(?<back> to (?:its owner's hand|their owners' hands))?$")]
    private static partial Regex Removal();

    [GeneratedRegex(@"^(?<verb>Destroy|Exile) all (?<what>.+)$")]
    private static partial Regex Sweep();

    [GeneratedRegex(@"^Return (?:up to two |(?<two>two ))?target (?<what>.+?) cards?(?<bound> with mana value \d+ or less)? from your graveyard to (?<to>your hand|the battlefield tapped|the battlefield)$")]
    private static partial Regex Regrowth();

    [GeneratedRegex(@"^Exile target (?<what>.+), then return it to the battlefield under its owner's control$")]
    private static partial Regex Blink();

    [GeneratedRegex(@"^Create a token that's a copy of target (?<what>artifact|(?:(?:non)?artifact )?creature(?: you control)?)(?<artifact>, except it's an artifact in addition to its other types)?$")]
    private static partial Regex Copy();

    [GeneratedRegex(@"^~ deals (?<n>\d+|X) damage to (?<who>target|each|any target) ?(?<what>.*)$")]
    private static partial Regex Damage();

    [GeneratedRegex(@"^~ deals damage equal to (?<count>the number of creatures you control|the greatest power among creatures you control) to target (?<what>.+)$")]
    private static partial Regex CountedDamage();

    [GeneratedRegex(@"^(?<who>[^,]+?)(?: gets? (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: and gains? (?<keywords>.+))?| gains? (?<keywords>.+)) until end of turn$")]
    private static partial Regex Pump();

    [GeneratedRegex(@"^(?:Target player creates|Create) (?<n>a|two|three|five) (?<p>\d)/(?<t>\d) (?<colors>colorless|\w+(?: and \w+)?) (?<sub>[A-Z]\w+(?: [A-Z]\w+)*) (?<artifact>artifact )?creature tokens?(?: with (?<keyword>\w+)(?<rest> \d and ""This token can't block\."")?)?(?<haste>\. It gains haste until end of turn)?(?<mana>\. It has ""Sacrifice this token: Add \{C\}\."")?$")]
    private static partial Regex Tokens();

    [GeneratedRegex(@"^(?:You )?[Dd]raw (?<n>a|two|three|four|X) cards?(?:, then discard (?<discard>a|two|three|four) cards?)?$")]
    private static partial Regex Draw();

    [GeneratedRegex(@"^(?:[Yy]ou )?[Gg]ain (?<n>\d+) life$")]
    private static partial Regex Gain();

    [GeneratedRegex(@"^Put (?<n>a|two) \+1/\+1 counters? on target creature$")]
    private static partial Regex Counters();

    private static int Number(string word) => word switch
    {
        "a" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5, "X" => AnnouncedX,
        _ => int.Parse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
    };

    private Player You => _game.Alice;

    private const string CounterExileClause = ". If that spell is countered this way, exile it instead of putting it into its owner's graveyard";

    private void Follow(string words, IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> offered)
    {
        var slot = 0;
        // Each sentence, and "A and B" of one ("you draw a card and gain 2 life"), in the order printed (CR 608.2c).
        var instructions = words.TrimEnd('.');
        if (FollowRevealedHand(instructions, picks, offered, ref slot)
            || FollowModeLook(instructions, picks, offered, ref slot))
        {
            slot.Should().Be(offered.Count);
            return;
        }
        var hasLinkedSentence = instructions.StartsWith("Counter target ", StringComparison.Ordinal)
            && instructions.EndsWith(CounterExileClause, StringComparison.Ordinal)
            || instructions.StartsWith("Create ", StringComparison.Ordinal) && Tokens().IsMatch(instructions);
        var sentences = hasLinkedSentence ? [instructions] : instructions.Split(". ");
        foreach (var sentence in sentences)
            foreach (var step in JoinedSteps().Split(sentence))
                Step(step, picks, offered, ref slot);
        slot.Should().Be(offered.Count, $"{_card}: every target slot is one \"target\" of the words \"{words}\"");
    }

    [GeneratedRegex(@" and (?=you gain|gain \d)")]
    private static partial Regex JoinedSteps();

    private void Step(string words, IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        var countedBoost = CountedBoostWords.Of(words);
        if (FollowTargetedPlayerInstruction(words, picks, offered, ref slot)) return;
        if (FollowLibraryInstruction(words, picks, offered, ref slot)) return;
        if (FollowReleaseInstruction(words, picks, offered, ref slot)) return;
        if (FollowSacrifice(words, picks, offered, ref slot)) return;
        if (FollowColoredInstruction(words, picks, offered, ref slot)) return;
        if (FollowGroupTap(words, picks, offered, ref slot)) return;
        if (FollowLibraryBottom(words, picks, offered, ref slot)) return;
        if (words == "It can't be regenerated") return;
        if (words == PreventChosenSource)
        {
            CheckChosenSourceIsPrevented();
            return;
        }
        // The permission to play them shows nothing on the table.
        if (words is "You may play those cards until your next end step"
            or "Until the end of your next turn, you may play those cards") return;
        if (words == "Exile the top two cards of your library")
        {
            FromLibrary(You, 2, ZoneType.Exile);
            return;
        }

        if (words == "Regenerate each creature you control")
        {
            // CR 701.19a: each gets a shield.
            foreach (var row in Battlefield("creature you control")) row.Shielded = true;
            return;
        }

        if (words == "Counter target activated or triggered ability")
        {
            // The Visionary, its controller's hand and their library stay as they were (CR 113.7a, 701.6a).
            var target = picks[slot];
            var entries = _game.Services.Stack.TargetableOnStack().OfType<Majik.Core.Stack.StackEntry>();
            offered[slot++].Should().Equal(entries);
            target.Should().BeOfType<Majik.Core.Stack.StackEntry>().Which.Object.Should().BeAssignableTo<Abilities.ITriggeredAbility>();
            return;
        }

        if (words.StartsWith("Counter target ", StringComparison.Ordinal))
        {
            // The one spell on the stack of that kind goes to its owner's named zone (CR 701.6a).
            var countered = (Majik.Core.Spells.Spell)picks[slot];
            offered[slot].Should().ContainSingle().Which.Should().BeSameAs(countered, $"{_card}: \"{words}\"");
            var noun = words["Counter target ".Length..].Split('.', 2)[0].Split(" unless ", 2)[0];
            CounterSpellGame.Is(countered.Card.Name, noun).Should().BeTrue($"{_card}: \"{words}\"");
            slot++;
            var zone = words.EndsWith(CounterExileClause, StringComparison.Ordinal) ? ZoneType.Exile : ZoneType.Graveyard;
            _rows.Add(new Row(countered.Card.Name, Table[countered.Card.Name], countered.Controller, zone, null));
            return;
        }
        if (words == "Search your library for a basic land card, reveal it, put it into your hand, then shuffle")
        {
            FromLibrary(You, 1);
        }
        else if (words == "Search your library for a land card, put that card onto the battlefield, then shuffle")
            FromLibrary(You, 1, ZoneType.Battlefield);
        else if (words == "Put your commander into your hand from the command zone")
            _rows.Single(row => row.Owner == You && row.Zone == ZoneType.Command).Zone = ZoneType.Hand;
        else if (words == "Each player shuffles their hand and graveyard into their library")
        {
            foreach (var row in _rows.Where(row => row.Zone is ZoneType.Hand or ZoneType.Graveyard))
                _library[row.Owner]++;
            _rows.RemoveAll(row => row.Zone is ZoneType.Hand or ZoneType.Graveyard);
        }
        else if (words == "Each player draws seven cards")
        {
            foreach (var player in _game.Players) FromLibrary(player, 7);
        }
        else if (words == "Create a Food token")
        {
            _rows.Add(new Row("Food Token", new(["artifact", "Food"], "", 0, 0, 0), You, ZoneType.Battlefield, null) { Token = "[artifact Food]" });
        }
        else if (CountedDamage().Match(words) is { Success: true } countedDamage)
        {
            var creatures = Battlefield("creatures you control");
            var amount = countedDamage.Groups["count"].Value == "the number of creatures you control"
                ? creatures.Count : Math.Max(0, creatures.Select(PowerOf).DefaultIfEmpty(0).Max());
            Hurt(Pick(countedDamage.Groups["what"].Value, picks, offered, ref slot)!, amount);
        }
        else if (DamageShieldWords.Read(words) is { } shield)
        {
            // A mode's X is the one announced for the spell (CR 107.3a).
            if (words.Contains(" next X ", StringComparison.Ordinal) && shield.Count is null) shield = shield with { Amount = AnnouncedX };
            var chosen = shield.HasTarget ? picks[slot++] : null;
            _damageShields.Add(shield.Watch(_game, You, source: null, chosen));
        }
        else if (InstructionGame.Read(words) is { Regenerates: false } instruction)
        {
            Player? chosen = null;
            if (instruction.TargetsPlayer)
            {
                offered[slot].Should().BeEquivalentTo(_game.Players
                    .Where(seat => !instruction.TargetsOpponent || seat != You).Cast<object>(),
                    options => options.ComparingByValue<object>());
                chosen = (Player)picks[slot++];
            }
            foreach (var player in _game.Players) _life[player] += instruction.LifeDelta(You, player, chosen);
        }
        else if (words is "Target creature you control fights target creature you don't control"
            or "Target creature you control fights target creature an opponent controls")
        {
            var mine = Pick("creature you control", picks, offered, ref slot)!;
            var theirs = Pick("creature you don't control", picks, offered, ref slot)!;
            // Each its power, at once (CR 701.14a, 701.14d).
            var (dealt, taken) = (PowerOf(mine), PowerOf(theirs));
            theirs.Damage += dealt;
            mine.Damage += taken;
        }
        else if (words is "Tap target creature" or "Tap one or two target creatures" or "Tap up to two target creatures")
        {
            Pick("creature", picks, offered, ref slot)!.Tapped = true;
        }
        else if (words is "Tap target permanent" or "Untap target permanent")
            Pick("permanent", picks, offered, ref slot)!.Tapped = words.StartsWith("Tap", StringComparison.Ordinal);
        else if (words == "Untap all creatures you control")
        {
            foreach (var row in Battlefield("creatures you control")) row.Tapped = false;
        }
        else if (words.EndsWith(CantBeBlocked, StringComparison.Ordinal) && words.StartsWith("Target ", StringComparison.Ordinal))
        {
            Pick(words["Target ".Length..^CantBeBlocked.Length], picks, offered, ref slot)!.Keywords.Add("unblockable");
        }
        else if (words is "Exile target card from a graveyard" or "Exile up to one target card from a graveyard")
        {
            // Any player's graveyard (CR 404.2); the board picks one card.
            Pick(AnyGraveyardCard, picks, offered, ref slot)!.Zone = ZoneType.Exile;
        }
        else if (words is "Exile all graveyards" or "Exile each opponent's graveyard")
        {
            // Rule 608.2c: include cards that entered a graveyard during an earlier mode.
            foreach (var row in _rows.Where(row => row.Zone == ZoneType.Graveyard
                && (words == "Exile all graveyards" || row.Owner != You)))
                row.Zone = ZoneType.Exile;
        }
        else if (words == "Exile target player's graveyard")
        {
            var owner = PickPlayer(picks, offered, ref slot);
            foreach (var row in _rows.Where(row => row.Zone == ZoneType.Graveyard && row.Owner == owner))
                row.Zone = ZoneType.Exile;
        }
        else if (words == ExileThreeFromOneGraveyard)
        {
            var named = _rows.Where(row => row is { Announced: ZoneType.Graveyard, Live: not null }).ToList();
            offered[slot++].Should().BeEquivalentTo(named.Select(row => row.Live),
                options => options.ComparingByValue<object>());
            picks.Count.Should().Be(3);
            var chosen = picks.Select(pick => named.Single(row => ReferenceEquals(row.Live, pick))).ToArray();
            chosen.Select(row => row.Owner).Distinct().Should().ContainSingle();
            foreach (var row in chosen) row.Zone = ZoneType.Exile;
        }
        else if (Regrowth().Match(words) is { Success: true } back)
        {
            // "two target ... cards": both are named and both come back (CR 601.2c, 115.3).
            var named = new List<Row>();
            for (var i = back.Groups["two"].Success ? 2 : 1; i > 0; i--)
                named.Add(Pick(back.Groups["what"].Value + back.Groups["bound"].Value + " card in your graveyard", picks, offered, ref slot)!);
            named.Distinct().Should().HaveCount(named.Count, $"{_card}: one card is not named twice");
            foreach (var card in named)
            {
                card.Zone = back.Groups["to"].Value == "your hand" ? ZoneType.Hand : ZoneType.Battlefield;
                card.Tapped = back.Groups["to"].Value.EndsWith("tapped", StringComparison.Ordinal);
            }
        }
        else if (Blink().Match(words) is { Success: true } blink)
        {
            var row = Pick(blink.Groups["what"].Value, picks, offered, ref slot)!;
            var card = (Card)row.Live!;
            _blinked.Add((card, card.Ref));
            row.Tapped = false;
            row.Zone = ZoneType.Battlefield;
        }
        else if (Copy().Match(words) is { Success: true } copy)
        {
            var model = Pick(copy.Groups["what"].Value, picks, offered, ref slot)!;
            var facts = copy.Groups["artifact"].Success && !model.Is("artifact")
                ? model.Facts with { Types = [.. model.Facts.Types, "artifact"] } : model.Facts;
            var colors = facts.Color.Length == 0 ? "colorless" : facts.Color;
            var types = facts.Types.Where(type => type is not ("creature" or "artifact"));
            var signature = facts.Types.Contains("creature")
                ? $"{colors} {(facts.Types.Contains("artifact") ? "artifact " : "")}creature "
                : facts.Types.Contains("artifact") ? "artifact " : "";
            _rows.Add(new Row(model.Name, facts, You, ZoneType.Battlefield, null)
            {
                Token = $"[{signature}{string.Join(' ', types)}]",
                Keywords = facts.Flying ? ["flying"] : [],
            });
        }
        else if (words == "Put a +1/+1 counter on target creature")
        {
            Pick("creature", picks, offered, ref slot)!.Plus++;
        }
        else if (words == "Put a +1/+1 counter on each creature you control")
        {
            foreach (var row in Battlefield("creatures you control")) row.Plus++;
        }
        else if (Removal().Match(words) is { Success: true } removal)
        {
            // Both targets are chosen first (CR 601.2c).
            var gone = new List<Row> { Pick(removal.Groups["what"].Value, picks, offered, ref slot)! };
            if (removal.Groups["second"].Success) gone.Add(Pick(removal.Groups["second"].Value, picks, offered, ref slot)!);
            foreach (var row in gone.Where(row => row.Zone == row.Announced))
                row.Zone = removal.Groups["verb"].Value switch { "Exile" => ZoneType.Exile, "Return" => ZoneType.Hand, _ => ZoneType.Graveyard };
        }
        else if (Sweep().Match(words) is { Success: true } sweep)
        {
            foreach (var row in Battlefield(sweep.Groups["what"].Value))
                row.Zone = sweep.Groups["verb"].Value == "Exile" ? ZoneType.Exile : ZoneType.Graveyard;
        }
        else if (Damage().Match(words) is { Success: true } damage)
        {
            var amount = Number(damage.Groups["n"].Value);
            if (damage.Groups["who"].Value == "each")
            {
                var nouns = damage.Groups["what"].Value;
                const string players = " and each player";
                if (nouns.EndsWith(players, StringComparison.Ordinal))
                {
                    foreach (var seat in _game.Players) _life[seat] -= amount;
                    nouns = nouns[..^players.Length];
                }
                foreach (var row in Battlefield(nouns)) Hurt(row, amount);
            }
            else
            {
                var what = damage.Groups["who"].Value == "any target" ? "creature or planeswalker or player" : damage.Groups["what"].Value;
                var at = picks[slot];
                if (Pick(what, picks, offered, ref slot) is { } row) Hurt(row, amount);
                else _life[(Player)at] -= amount;
            }
        }
        else if (Tokens().Match(words) is { Success: true } token)
        {
            // A token without a printed name is named for its subtypes and "Token" (CR 111.4).
            var creator = words.StartsWith("Target player creates ", StringComparison.Ordinal)
                ? PickPlayer(picks, offered, ref slot) : You;
            var kinds = token.Groups["sub"].Value.Split(' ');
            var artifact = token.Groups["artifact"].Success;
            for (var i = Number(token.Groups["n"].Value); i > 0; i--)
                _rows.Add(new Row(token.Groups["sub"].Value + " Token", new([.. artifact ? new[] { "artifact" } : [], "creature", .. kinds],
                    token.Groups["colors"].Value, Number(token.Groups["p"].Value), Number(token.Groups["t"].Value), 0),
                    creator, ZoneType.Battlefield, null)
                {
                    Token = $"[{token.Groups["colors"].Value} {(artifact ? "artifact " : "")}creature {string.Join(' ', kinds)}]",
                    Keywords = [
                        .. token.Groups["keyword"].Success && !token.Groups["rest"].Success ? new[] { token.Groups["keyword"].Value } : [],
                        .. token.Groups["haste"].Success ? new[] { "haste" } : [],
                    ],
                });
        }
        else if (Pump().Match(countedBoost?.FixedWords ?? words) is { Success: true } pump)
        {
            var who = pump.Groups["who"].Value;
            who = char.ToLowerInvariant(who[0]) + who[1..];
            List<Row> grown;
            if (who is "two target creatures each" or "one or two target creatures each" or "up to two target creatures each"
                or "up to two target creatures you control each")
            {
                // The fewest the words allow are chosen, and one where they allow none.
                grown = [];
                for (var i = who.StartsWith("two ", StringComparison.Ordinal) ? 2 : 1; i > 0; i--)
                    grown.Add(Pick(who.Contains("you control", StringComparison.Ordinal) ? "creature you control" : "creature",
                        picks, offered, ref slot)!);
            }
            else
            {
                grown = who.StartsWith("target ", StringComparison.Ordinal)
                    ? [Pick(who["target ".Length..], picks, offered, ref slot)!]
                    : Battlefield(who.StartsWith("all ", StringComparison.Ordinal) ? who["all ".Length..] : who);
            }

            var keywords = pump.Groups["keywords"].Success
                ? pump.Groups["keywords"].Value.Split([", and ", ", ", " and "], StringSplitOptions.None) : [];
            foreach (var row in grown)
            {
                if (pump.Groups["p"].Success)
                {
                    var amount = countedBoost?.Noun switch
                    {
                        null => 1,
                        "creatures you control" => Battlefield("creature you control").Count,
                        _ => throw new InvalidOperationException($"No modal board count for '{countedBoost.Noun}'."),
                    };
                    row.Power += Number(pump.Groups["p"].Value) * amount;
                    row.Toughness += Number(pump.Groups["t"].Value) * amount;
                }

                row.Keywords = [.. row.Keywords.Union(keywords)];
            }
        }
        else if (words == "Switch target creature's power and toughness until end of turn")
        {
            var creature = Pick("creature", picks, offered, ref slot)!;
            creature.Switched = !creature.Switched;
        }
        else if (Counters().Match(words) is { Success: true } counters)
        {
            Pick("creature", picks, offered, ref slot)!.Plus += Number(counters.Groups["n"].Value);
        }
        else if (words == "Tap up to two target creatures")
        {
            Pick("creature", picks, offered, ref slot)!.Tapped = true;
        }
        else if (words == "Surveil 2, then draw two cards")
        {
            // CR 701.25a: the seat surveils the two Forests on top into its graveyard, then draws two more.
            _library[You] -= 2;
            for (var i = 0; i < 2; i++) _rows.Add(new Row("Forest", Table["Forest"], You, ZoneType.Graveyard, null));
            FromLibrary(You, 2);
        }
        else if (Draw().Match(words) is { Success: true } draw)
        {
            FromLibrary(You, Number(draw.Groups["n"].Value));
            if (draw.Groups["discard"].Success) Discard(You, Number(draw.Groups["discard"].Value));
        }
        else if (Gain().Match(words) is { Success: true } gain)
        {
            _life[You] += Number(gain.Groups["n"].Value);
        }
        else
        {
            throw new InvalidOperationException($"{_card}: this check does not know the words \"{words}\". Teach it them.");
        }
    }

    // "... if it's blue" is no part of the target words (CR 115.1): any object is offered. The proof aims at one of the color.
    private bool FollowColoredInstruction(string words, IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        const string condition = " if it's ";
        var at = words.IndexOf(condition, StringComparison.Ordinal);
        if (at < 0) return false;
        var (instruction, color) = (words[..at], words[(at + condition.Length)..]);
        if (instruction == "Counter target spell")
        {
            Table[((Majik.Core.Spells.Spell)picks[slot]).Card.Name].Color.Split(' ').Should().Contain(color);
            Step(instruction, picks, offered, ref slot);
            return true;
        }

        instruction.Should().Be("Destroy target permanent", $"{_card}: this check knows no other words before \"{condition}\"");
        var row = Pick("permanent", picks, offered, ref slot)!;
        row.Facts.Color.Split(' ').Should().Contain(color);
        row.Zone = ZoneType.Graveyard;
        return true;
    }

    private const string AnyGraveyardCard = "card from a graveyard";
    internal const string ExileThreeFromOneGraveyard = "Exile up to three target cards from a single graveyard";

    private const string CantBeBlocked = " can't be blocked this turn";

    /// <summary>No creature of another player may block it (CR 509.1b).</summary>
    internal static bool Unblockable(TestGame game, Permanent attacker) => game.Players
        .Where(player => !ReferenceEquals(player, attacker.Controller))
        .SelectMany(player => player.Zones.Battlefield.GetCards().OfType<Creature>())
        .All(blocker => !BlockLegality.CanBlock(blocker, attacker, game.Services.Effects));

    private static void Hurt(Row row, int amount)
    {
        if (row.Is("creature")) row.Damage += amount;
        else row.Loyalty -= amount;
    }

    // The libraries of the table hold Forests alone.
    private void FromLibrary(Player player, int count, ZoneType to = ZoneType.Hand)
    {
        _library[player] -= count;
        for (var i = 0; i < count; i++) _rows.Add(new Row("Forest", Table["Forest"], player, to, null));
    }

    // ---- what a phrase names ----

    private List<Row> Battlefield(string phrase) =>
        [.. _rows.Where(row => row.Zone == ZoneType.Battlefield && Names(phrase, row))];

    /// <summary>The row picked for a slot; null for a player. The engine offers the slot exactly what the phrase names.</summary>
    private Row? Pick(string phrase, IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> offered, ref int slot)
    {
        const string Grave = " card in your graveyard";
        var inGraveyard = phrase.EndsWith(Grave, StringComparison.Ordinal);
        var named = phrase == AnyGraveyardCard ? []
            : inGraveyard
            ? [.. _rows.Where(row => row is { Announced: ZoneType.Graveyard, Live: not null } && row.Owner == You && Names(phrase[..^Grave.Length], row))]
            : _rows.Where(row => row is { Announced: ZoneType.Battlefield, Live: not null } && Names(phrase, row)).ToList();
        if (phrase == AnyGraveyardCard)
            named = _rows.Where(row => row is { Announced: ZoneType.Graveyard, Live: not null }).ToList();
        var expected = named.Select(row => row.Live!).ToList();
        if (phrase.Contains("player", StringComparison.Ordinal)) expected.AddRange(_game.Players);
        offered[slot].Should().BeEquivalentTo(expected, options => options.ComparingByValue<object>(),
            $"{_card}: \"{phrase}\" names these and nothing else");
        var pick = picks[slot++];
        return pick is Player ? null : named.Single(row => ReferenceEquals(row.Live, pick));
    }

    [GeneratedRegex(@"^(?<nouns>.+?)(?: (?<with>with|without) (?<what>flying|power or toughness|power|toughness|mana value)(?: (?<n>\d) or (?<way>greater|less))?)?(?<side> you control| you don't control| an opponent controls| your opponents control)?$")]
    private static partial Regex Phrase();

    private bool Names(string phrase, Row row)
    {
        if (phrase == "attacking or blocking creature") return row.Is("creature") && (row.Attacking || row.Blocking);
        var match = Phrase().Match(phrase);
        match.Success.Should().BeTrue(phrase);
        if (match.Groups["side"].Success && match.Groups["side"].Value == " you control" != (row.Owner == You)) return false;
        if (match.Groups["with"].Success)
        {
            var what = match.Groups["what"].Value;
            if (what == "flying")
            {
                if (row.Facts.Flying != (match.Groups["with"].Value == "with")) return false;
            }
            else
            {
                var value = what == "power" ? PowerOf(row) : what == "toughness" ? ToughnessOf(row)
                    : what == "mana value" ? row.Facts.ManaValue
                    : match.Groups["way"].Value == "greater" ? Math.Max(PowerOf(row), ToughnessOf(row))
                    : Math.Min(PowerOf(row), ToughnessOf(row));
                var bound = Number(match.Groups["n"].Value);
                if (match.Groups["way"].Value == "greater" ? value < bound : value > bound) return false;
            }
        }
        return NounSplit().Split(match.Groups["nouns"].Value).Any(noun => IsA(noun, row));
    }

    [GeneratedRegex(@" or | and ")]
    private static partial Regex NounSplit();

    // Every word before the noun must hold as well: "nonartifact, nonblack creature", "Zombie creature".
    private static bool IsA(string noun, Row row) => noun.Split(' ').All(word => word.TrimEnd(',') switch
    {
        "permanent" or "permanents" => !row.Is("instant") && !row.Is("sorcery"),
        "each" => true,
        "nonblack" => row.Facts.Color != "black",
        "nonartifact" => !row.Is("artifact"),
        "noncreature" => !row.Is("creature"),
        "nonland" => !row.Is("land"),
        "nonbasic" => !row.Is("basic"),
        "non-Human" => !row.Is("Human"),
        "non-Dragon" => !row.Is("Dragon"),
        "monocolored" => row.Facts.Color.Length > 0,
        "tokens" => row.Token.Length > 0,
        "white" or "blue" or "black" or "red" or "green" => row.Facts.Color.Split(' ').Contains(word),
        "attacking" => row.Attacking,
        "tapped" => row.Tapped,
        "multicolored" => row.Facts.Color.Contains(' '),
        "player" => false,
        var kind when row.Is(kind) || kind.EndsWith('s') && row.Is(kind[..^1]) => true,
        "creature" or "creatures" or "artifact" or "artifacts" or "enchantment" or "enchantments" or "planeswalker"
            or "planeswalkers" or "instant" or "sorcery" or "Vehicle" or "Vampire" or "Dragon" or "Zombie" or "Wall" or "Pirate" or "Human" or "Hero" or "Villain" or "Cleric" or "land" or "Equipment" or "Aura" => false,
        var unknown => throw new InvalidOperationException($"This check does not know the word \"{unknown}\". Teach it that."),
    });

    // ---- how it looks after ----

    // Glorious Anthem: creatures its controller controls get +1/+1.
    private int Anthems(Row row) => row.Is("creature") && row.Zone == ZoneType.Battlefield
        ? _rows.Count(other => other.Name == "Glorious Anthem" && other.Zone == ZoneType.Battlefield && other.Owner == row.Owner) : 0;

    private int PowerOf(Row row) =>
        (row.Switched ? row.Facts.Toughness + row.Toughness : row.Facts.Power + row.Power) + row.Plus + Anthems(row);

    private int ToughnessOf(Row row) =>
        (row.Switched ? row.Facts.Power + row.Power : row.Facts.Toughness + row.Toughness) + row.Plus + Anthems(row);

    // CR 704.3, 704.5f-i, until nothing more dies.
    private void Settle()
    {
        while (_rows.Where(row => row.Zone == ZoneType.Battlefield
                   && (row.Is("creature") && ToughnessOf(row) <= row.Damage || row.Is("planeswalker") && row.Loyalty <= 0)).ToList()
               is { Count: > 0 } dying)
            foreach (var row in dying) row.Zone = ZoneType.Graveyard;
    }

    private string Line(Row row) => row.Zone != ZoneType.Battlefield ? $"{row.Owner.Name} {row.Zone}: {row.Name}"
        : $"{row.Owner.Name} {row.Zone}: {row.Name}{row.Token}"
            + (row.Is("creature") ? $" {PowerOf(row)}/{ToughnessOf(row)} damage {row.Damage}" : "")
            + $" +1/+1 {row.Plus} loyalty {row.Loyalty} tapped {row.Tapped}" + (row.Shielded ? " shield" : "")
            + string.Concat(row.Keywords.Order(StringComparer.Ordinal).Select(keyword => $" {keyword}"));

    private static readonly string[] Gained =
        ["deathtouch", "double strike", "fear", "first strike", "flying", "haste", "hexproof", "indestructible", "lifelink",
            "prowess", "trample", "vigilance"];

    private string Live(Player owner, ZoneType zone, ICard card)
    {
        if (zone != ZoneType.Battlefield) return $"{owner.Name} {zone}: {card.Name}";
        var permanent = (Permanent)card;
        var token = "";
        if (permanent.IsToken)
        {
            var colors = CurrentCharacteristics.Colors(card).Select(color => color.ToString().ToLowerInvariant()).ToList();
            var printed = _rows.FirstOrDefault(row => row.Token.Length > 0 && row.Name == card.Name)?.Facts.Color.Split(" and ") ?? [];
            // The printed order of two colours is no difference.
            var said = colors.Count == 0 ? "colorless" : string.Join(" and ", colors.OrderBy(color => Array.IndexOf(printed, color)));
            var subtypes = CurrentCharacteristics.Subtypes(card);
            var kinds = (_rows.FirstOrDefault(row => row.Token.Length > 0 && row.Name == card.Name)?.Facts.Types
                ?? card.Name.Split(' ')).Where(kind => subtypes.Any(sub => sub.ToString() == kind));
            var types = CurrentCharacteristics.IsCreature(card)
                ? $"{said} {(CurrentCharacteristics.HasType(card, CardType.Artifact) ? "artifact " : "")}creature "
                : CurrentCharacteristics.HasType(card, CardType.Artifact) ? "artifact " : "";
            token = $"[{types}{string.Join(' ', kinds)}]";
        }
        var strong = Gained.Where(keyword => permanent.HasEffectiveKeyword(char.ToUpperInvariant(keyword[0]) + keyword[1..]));
        return $"{owner.Name} {zone}: {card.Name}{token}"
            + (CurrentCharacteristics.IsCreature(card)
                ? $" {permanent.GetEffectivePower()}/{permanent.GetEffectiveToughness()} damage {permanent.MarkedDamage}" : "")
            + $" +1/+1 {permanent.Counters.Count(CounterType.PlusOnePlusOne)} loyalty {permanent.Counters.Count(CounterType.Loyalty)}"
            + $" tapped {permanent.IsTapped}" + (permanent.HasRegenerationShield ? " shield" : "") + string.Concat(strong.Order(StringComparer.Ordinal).Select(keyword => $" {keyword}"))
            + (CurrentCharacteristics.IsCreature(card) && Unblockable(_game, permanent) ? " unblockable" : "");
    }

    /// <summary>What was tapped to pay for the spell (convoke, CR 702.51a) is its cost, not what its words do.</summary>
    internal void Paid(RequiredCastPaymentFixture? payment = null)
    {
        if (payment is not null)
            foreach (var (card, zone) in payment.Moves)
                if (_rows.SingleOrDefault(row => ReferenceEquals(row.Live, card)) is { } paid) paid.Zone = zone;
        foreach (var row in _rows.Where(row => !row.InitiallyTapped && row.Live is Permanent { IsTapped: true, Zone: ZoneType.Battlefield }
            && !_blinked.Exists(blink => ReferenceEquals(blink.Card, row.Live)))) row.Tapped = true;
    }

    /// <summary>The game looks as the printed words say, spell aside.</summary>
    internal void ShouldBe(ICard spell, string context)
    {
        foreach (var (card, original) in _blinked)
            card.Ref.Should().NotBe(original, $"{context}: the exiled permanent is a new object");
        CheckDiscards(spell, context);
        foreach (var observe in _releaseChecks) observe(context);
        foreach (var observe in _damageShields) observe(1);
        CheckLibraryInstructions(context);
        CheckRequiredAttacks(context);

        // CR 704.5d: a token that left the battlefield is nowhere.
        _rows.RemoveAll(row => row.Token.Length > 0 && row.Zone != ZoneType.Battlefield);
        CompleteGroupTapOutcome();
        CheckLibraryBottom(context);
        var actual = _game.Players.SelectMany(player =>
                new[] { ZoneType.Battlefield, ZoneType.Hand, ZoneType.Graveyard, ZoneType.Exile, ZoneType.Command }.SelectMany(zone =>
                    player.Zones.GetZone(zone).GetCards().Where(card => !ReferenceEquals(card, spell)).Select(card => Live(player, zone, card))))
            .Order(StringComparer.Ordinal);
        string.Join("\n", actual).Should().Be(string.Join("\n", _rows.Where(row => row.Zone != ZoneType.Library)
            .Select(Line).Order(StringComparer.Ordinal)), $"{context}: {string.Join(" / ", _words)}");
        foreach (var player in _game.Players)
            (player.LifeTotal, player.Zones.Library.Count).Should().Be((_life[player], _library[player]), $"{context}: {string.Join(" / ", _words)} ({player.Name})");
    }
}
