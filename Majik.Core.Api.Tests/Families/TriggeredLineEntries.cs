using System.Globalization;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The games of a trigger on an entry (#6546): "Whenever [~ or] [another] [noun] [you control] enters". What enters is worked out
/// from the printed words alone: one permanent of exactly what the noun says, and for each word of it one that lacks only that
/// word, each under either player. The ability triggers for the first of those and for none of the others, and what it does is
/// what its effect says (CR 603.2, 603.6a).
/// </summary>
internal static partial class TriggeredLineGames
{
    /// <summary>The words of an entry trigger: whether the source's own entry counts, "another", and whose permanent.</summary>
    internal sealed record Entry(bool OrSelf, bool Another, bool OneOrMore, string Controller, string Noun);

    private const string AuraCard = "Curse of Opulence";

    private static readonly string[] ColorWords = ["white", "blue", "black", "red", "green"];

    /// <summary>The entry a trigger names, or null for a trigger on anything else (and on the source's own entry alone).</summary>
    internal static Entry? EntryOf(string trigger)
    {
        var prefix = trigger.StartsWith("Whenever ", StringComparison.Ordinal) ? "Whenever "
            : trigger.StartsWith("When ", StringComparison.Ordinal) ? "When " : null;
        if (prefix is null) return null;
        var rest = trigger[prefix.Length..];
        var orSelf = rest.StartsWith("~ or ", StringComparison.Ordinal);
        if (orSelf) rest = rest["~ or ".Length..];

        var another = false;
        var many = false;
        foreach (var article in new[] { "another ", "an ", "a ", "one or more " })
        {
            if (!rest.StartsWith(article, StringComparison.Ordinal)) continue;
            another = article == "another ";
            many = article == "one or more ";
            rest = rest[article.Length..];
            break;
        }
        if (rest == trigger[prefix.Length..] || orSelf && !another) return null;

        var controller = "any";
        foreach (var (suffix, who) in new[] { (" enters under your control", "you"), (" enter under your control", "you"),
                     (" enters under an opponent's control", "opponent"), (" enter under an opponent's control", "opponent") })
        {
            if (!rest.EndsWith(suffix, StringComparison.Ordinal)) continue;
            controller = who;
            rest = rest[..^suffix.Length] + " enters";
            break;
        }
        if (!rest.EndsWith(" enters", StringComparison.Ordinal) && !rest.EndsWith(" enter", StringComparison.Ordinal)) return null;
        rest = rest[..rest.LastIndexOf(" enter", StringComparison.Ordinal)];
        foreach (var (words, who) in new[] { (" you control", "you"), (" an opponent controls", "opponent") })
        {
            if (!rest.Contains(words, StringComparison.Ordinal)) continue;
            controller = who;
            rest = rest.Replace(words, "", StringComparison.Ordinal);
        }
        if (many && rest.StartsWith("other ", StringComparison.Ordinal))
        {
            another = true;
            rest = rest["other ".Length..];
        }
        return new Entry(orSelf, another, many, controller, rest);
    }

    internal static int EntryPower(Entry entry) => ReadNoun(Nouns(entry.Noun)[0]).PowerAtLeast ?? 3;

    /// <summary>The one noun, or the two that "or" joins: a "nontoken" before the first and a "creature" after the second are
    /// said of both (CR 205.2a, 205.3). The "or" of "power 2 or less" joins no nouns. "Historic" is any of three (CR 700.6).</summary>
    private static string[] Nouns(string noun)
    {
        var words = noun.Split(' ');
        if (Array.IndexOf(words, "historic") is >= 0 and var historic && words[(historic + 1)..] is ["permanent"])
            return [.. new[] { "legendary permanent", "artifact", "Saga" }.Select(kind => string.Join(' ', words[..historic].Append(kind)))];
        var or = Array.IndexOf(words, "or");
        if (or < 0 || words[or + 1] is "greater" or "less") return [noun];
        var before = words[0] == "nontoken" ? 1 : 0;
        var after = words[^1] == "creature" && words.Length > or + 2 ? 1 : 0;
        string Of(int start, int end) => string.Join(' ', words[..before].Concat(words[start..end]).Concat(words[^after..].Take(after)));
        return [Of(before, or), Of(or + 1, words.Length - after)];
    }

    /// <summary>What a noun says of a permanent: its types, subtype, color, supertype, whether it is a token, a keyword and a power.</summary>
    private sealed record Spec(bool Creature, bool Artifact, bool Enchantment, bool Land, CardSubtype? Subtype, ManaColor? Color,
        bool Legendary, bool NonToken, string? Keyword, int? PowerAtLeast, int? PowerAtMost, bool Token = false,
        bool Permanent = false, bool NonBasic = false, bool Planeswalker = false, bool Snow = false, CardSubtype? Not = null,
        PrintedBaseSize? BaseSize = null, bool Colorless = false);

    private static Spec ReadNoun(string noun)
    {
        var size = PrintedBaseSize.Of(noun);
        var words = (size is null ? noun : PrintedBaseSize.Phrase().Replace(noun, "").Trim()).Split(' ');
        bool creature = false, artifact = false, enchantment = false, land = false, legendary = false, nonToken = false, permanent = false,
            token = false, nonBasic = false, planeswalker = false, snow = false, colorless = false;
        CardSubtype? subtype = null, not = null;
        ManaColor? color = null;
        string? keyword = null;
        int? least = null, most = null;
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            switch (word)
            {
                case "creature" or "creatures": creature = true; break;
                case "artifact": artifact = true; break;
                case "enchantment": enchantment = true; break;
                case "land": land = true; break;
                case "planeswalker": planeswalker = true; break;
                case "permanent": permanent = true; break;
                case "legendary": legendary = true; break;
                case "snow": snow = true; break;
                case "colorless": colorless = true; break;
                case "nontoken": nonToken = true; break;
                case "token" or "tokens": token = true; break;
                case "nonbasic": nonBasic = true; break;
                case "with" when words[i + 1] == "power":
                    var n = int.Parse(words[i + 2], CultureInfo.InvariantCulture);
                    if (words[i + 4] == "greater") least = n; else most = n;
                    i += 4;
                    break;
                case "with": keyword = char.ToUpperInvariant(words[i + 1][0]) + words[i + 1][1..]; i++; break;
                default:
                    // "non-Human": every permanent of the noun but one of that subtype (CR 205.3).
                    if (word.StartsWith("non-", StringComparison.Ordinal) && Enum.TryParse(word[4..], out CardSubtype excluded)) not = excluded;
                    else if (ColorWords.Contains(word)) color = Enum.Parse<ManaColor>(word, ignoreCase: true);
                    else if (Enum.TryParse<CardSubtype>(word, ignoreCase: false, out var named)) subtype = named;
                    else throw new NotSupportedException($"The games do not know the word '{word}' of '{noun}'.");
                    break;
            }
        }

        // A creature subtype or a creature noun is a creature; a land type is a land; "artifact creature" is both.
        if (subtype is { } s && !creature && !artifact && !enchantment && !land)
            if (LandSubtypes.All.Contains(s)) land = true;
            else if (SubtypeClasses.Enchantments.Contains(s)) enchantment = true;
            else if (ArtifactSubtypes.All.Contains(s)) artifact = true;
            else creature = true;
        if (permanent || !creature && !artifact && !enchantment && !land && !planeswalker) creature = true;
        return new Spec(creature, artifact, enchantment, land, subtype, color, legendary, nonToken, keyword, least, most, token,
            permanent, nonBasic, planeswalker, snow, not, size, colorless);
    }

    private static string Symbol(ManaColor color) => color switch
    {
        ManaColor.White => "W", ManaColor.Blue => "U", ManaColor.Black => "B", ManaColor.Red => "R", _ => "G",
    };

    /// <summary>The permanent <paramref name="spec"/> says, as a definition: the power is the one a bound asks for.</summary>
    private static CardDefinition Definition(Spec spec, string label, bool basic = false)
    {
        var name = $"Fixture Entrant ({label})";
        var cost = spec.Color is { } color ? "{" + Symbol(color) + "}" : spec.Land ? "" : "{2}";
        var power = spec.BaseSize?.Power ?? spec.PowerAtLeast ?? spec.PowerAtMost ?? 2;
        CardDefinitionBuilder builder;
        if (spec.Creature)
        {
            builder = CardDefinition.Creature(name, cost, power, spec.BaseSize?.Toughness ?? 3);
            if (spec.Artifact) builder = builder.WithType(CardType.Artifact);
            if (spec.Enchantment) builder = builder.WithType(CardType.Enchantment);
        }
        else if (spec.Land) builder = CardDefinition.Land(name);
        else if (spec.Artifact) builder = CardDefinition.Artifact(name, cost);
        else builder = CardDefinition.Enchantment(name, cost);
        if (spec.Subtype is { } subtype) builder = builder.WithSubtypes(subtype);
        if (spec.Legendary) builder = builder.WithSupertype(CardSupertype.Legendary);
        if (spec.Snow) builder = builder.WithSupertype(CardSupertype.Snow);
        // A land the words exclude as basic has that supertype (CR 205.4c).
        if (basic)
            builder = builder.WithSupertype(CardSupertype.Basic);
        if (spec.Keyword is { } keyword) builder = builder.WithKeyword(keyword);
        return builder.Build();
    }

    private sealed record Candidate(string Label, bool Yours, bool Fires, Func<TestGame, Player, Permanent> Enter, bool Token = false);

    /// <summary>One permanent of exactly what the noun says and, for each of its words, one that lacks only that word; each under
    /// you and under your foe. Only those under the controller the words name, and the exact one, trigger.</summary>
    private static IEnumerable<Candidate> Candidates(Entry entry, bool needsUniqueTokenName)
    {
        var said = Nouns(entry.Noun).Select(ReadNoun).ToArray();
        var spec = said[0];
        var misses = new List<(string Label, Func<Func<TestGame, Player, Permanent>> Make)>();

        // Each has its own name, so no two legendary ones meet the legend rule (CR 704.5j).
        // An Aura enters attached to something (CR 303.4f), which only a card that says what it enchants can do.
        Func<TestGame, Player, Permanent> Basic() => (game, player) => (Permanent)game.Enter(player,
            (Card)DefinitionBuild.Build(Definition(spec, "basic", basic: true), player));

        // A planeswalker enters with loyalty, which a real card has.
        Func<TestGame, Player, Permanent> Card(Spec s) => s.Planeswalker
            ? (game, player) => (Permanent)game.Enter(player, "Chandra Nalaar")
            : s is { Enchantment: true, Subtype: CardSubtype.Aura, Creature: false }
            ? (game, player) => (Permanent)game.Enter(player, AuraCard)
            : (game, player) =>
                (Permanent)game.Enter(player, (Card)DefinitionBuild.Build(Definition(s, $"{s}"), player));

        Func<TestGame, Player, Permanent> Token(Spec s) => (game, player) =>
        {
            // Let the token test the noun: its model must not stop the name condition first (CR 201.2a).
            var owner = needsUniqueTokenName ? game.Players.First(seat => seat != player) : player;
            var original = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(Definition(s, "a token's original"), owner));
            return TokenFactory.CreateCopies(original, player, entry.OneOrMore ? 2 : 1, game.Services.Zones)[0];
        };

        if (said.Length == 1)
        {
            // A different type: "creature" is missed by a land, every other type by a creature.
            // "Permanent" names every type, so no other type misses it (CR 110.1).
            if (!spec.Permanent && (spec.Subtype is null || !spec.Creature))
                misses.Add(("another type", () => Card(spec.Creature && !spec.Land
                    ? new Spec(false, false, false, true, null, null, false, false, null, null, null)
                    : new Spec(true, false, false, false, null, spec.Color, false, false, null, null, null))));
            if (spec.Not is { } excluded) misses.Add(("the excluded subtype", () => Card(spec with { Subtype = excluded, Not = null })));
            if (spec.Creature && spec.Artifact) misses.Add(("not an artifact", () => Card(spec with { Artifact = false })));
            if (spec.Subtype is not null) misses.Add(("no subtype", () => Card(spec with { Subtype = null })));
            if (spec.Color is { } color)
                misses.Add(("another color", () => Card(spec with { Color = color == ManaColor.Blue ? ManaColor.Red : ManaColor.Blue })));
            if (spec.Colorless)
                misses.Add(("a colored permanent", () => Card(spec with { Color = ManaColor.Green })));
            if (spec.Legendary) misses.Add(("not legendary", () => Card(spec with { Legendary = false })));
            if (spec.Snow) misses.Add(("not snow", () => Card(spec with { Snow = false })));
            if (spec.Keyword is not null) misses.Add(("no keyword", () => Card(spec with { Keyword = null })));
            if (spec.PowerAtLeast is { } least and > 0) misses.Add(("power one lower", () => Card(spec with { PowerAtLeast = least - 1 })));
            if (spec.PowerAtMost is { } most) misses.Add(("power one higher", () => Card(spec with { PowerAtMost = most + 1 })));
            if (spec.BaseSize is { } size)
            {
                misses.Add(("base power one higher", () => Card(spec with { BaseSize = size with { Power = size.Power + 1 } })));
                misses.Add(("base toughness one higher", () => Card(spec with { BaseSize = size with { Toughness = size.Toughness + 1 } })));
            }
            if (spec.NonBasic) misses.Add(("a basic land", Basic));
            if (spec.NonToken) misses.Add(("a token", () => Token(spec)));
            if (spec.Token) misses.Add(("a card, not a token", () => Card(spec with { Token = false })));
        }
        else
        {
            misses.Add(("neither noun", () => Card(spec.Subtype is null
                ? new Spec(false, false, false, true, null, null, false, false, null, null, null)
                : spec with { Subtype = null, Creature = true, Artifact = false, Enchantment = false })));
            if (spec.NonToken) misses.AddRange(said.Select(one => ($"a token {one.Subtype}", (Func<Func<TestGame, Player, Permanent>>)(() => Token(one)))));
        }

        foreach (var yours in new[] { true, false })
        {
            var fires = entry.Controller switch { "you" => yours, "opponent" => !yours, _ => true };
            foreach (var one in said)
            {
                yield return new Candidate("the permanent the words say", yours, fires, one.Token ? Token(one) : Card(one), one.Token);
                if (entry.OneOrMore && one is { BaseSize: not null, Token: false, NonToken: false })
                    yield return new Candidate("two matching tokens enter together", yours, fires, Token(one), Token: true);
            }
            if (entry.Noun is "token" or "tokens")
                yield return new Candidate("a noncreature token", yours, fires,
                    Token(spec with { Creature = false, Artifact = true }), Token: true);
            foreach (var (label, make) in misses) yield return new Candidate(label, yours, false, make());
        }
    }

    // The ability offers exactly the permanents the words name (CR 603.3d). One that offers fewer or more fails here, and not
    // as an answer the engine refuses.
    private static void Aim(TestGame game, TriggeredWords words, Player you, Permanent[]? targets, Func<Permanent?> source)
    {
        if (words.Dealt is not null) AimDamage(game, you, words, source);
        if (targets is null) return;
        game.Script(you).OtherTargets = request =>
        {
            var named = game.Players.SelectMany(player => player.Zones.Battlefield.GetCards()).OfType<Permanent>()
                .Where(p => Picks(TargetNoun(words.Subject).Filter, p, source(), you, []));
            request.LegalCandidates.ToHashSet(ReferenceEqualityComparer.Instance).SetEquals(named).Should().BeTrue(
                $"'{request.Description}' offers what '{words.Subject}' names");
            return targets;
        };
    }

    /// <summary>
    /// A trigger on an entry: first the source's own entry when provided, then each permanent of
    /// <see cref="Candidates"/> enters and the ability is looked at around its resolution; a permanent the words do not name
    /// leaves nothing waiting (CR 603.6a). With <paramref name="sourceLeaves"/>, the source leaves once the first one has triggered
    /// it (CR 400.7, 608.2h).
    /// </summary>
    private static async Task PlayEntry(TestGame game, Player you, Player foe, TriggeredWords words, Entry entry,
        Func<Permanent>? enter, Permanent? source, Board board, bool sourceLeaves)
    {
        if (enter is not null)
        {
            var chosen = Chosen(words, board, null, you);
            Aim(game, words, you, chosen, () => source);
            source = enter();
            if (words.Own is CountedAmountEffectGame && CountedWords.Of(words.OwnWords!) is { ReadsSourceBody: true })
                ObjectAmountWitness.SeparateBody(game, source);
            CounterActionStepsEffectGame.SeedSourceCounters(words, source);
            Attach(source, words, board);
            if (entry is { Another: true, OrSelf: false })
            {
                game.Services.Triggers.PendingCount.Should().Be(0, "another excludes the source even when it matches the noun");
            }
            else
            {
                if (sourceLeaves) Leave(game, source);
                var before = Look(game, words, source, you, chosen, [], board, entrant: source);
                // CR 603.5: the question waits for the resolution.
                if (words.Optional && game.Services.Triggers.PendingCount > 0) game.Script(you).QueueYesNo(true);
                await game.ResolveAsync();
                Compare(game, you, words, before, Capture(game, words));
                if (sourceLeaves) return;
            }
        }
        else
        {
            Attach(source!, words, board);
        }

        var bearer = source!;
        var candidates = Candidates(entry, needsUniqueTokenName: words.If == EntrantNamesConditionGame.Text);
        var returnsSource = words.Returns && IsSource(words.Subject);
        // Test near misses before the first matching entry consumes a token copy (CR 704.5d).
        foreach (var candidate in returnsSource ? candidates.OrderBy(candidate => candidate.Fires) : candidates)
        {
            if (returnsSource && bearer.Zone == ZoneType.Hand)
            {
                if (bearer.IsToken) return;
                // Each matching entry gets to see the source, even when the last one returned it (CR 400.3).
                using (game.Game.EnterScope())
                    game.Services.Zones.MoveCard(bearer, ZoneType.Hand, ZoneType.Battlefield, you);
            }
            var script = words.Optional ? game.Script(you) : null;
            var asked = script?.YesNoAsked.Count ?? 0;
            var player = candidate.Yours ? you : foe;
            var label = $"{words.Trigger}: {candidate.Label} under {player.Name}";
            Permanent[]? targets = null;
            if (candidate.Fires)
            {
                targets = Chosen(words, board, bearer, you);
                Aim(game, words, you, targets, () => bearer);
            }

            var entrant = candidate.Enter(game, player);
            if (candidate.Fires && words.Own is CountedAmountEffectGame
                && CountedWords.Of(words.OwnWords!) is { ReadsEntrant: true })
                ObjectAmountWitness.SeparateBody(game, entrant);
            // CR 603.2c, 614.1a: a token batch triggers "one or more" just once even when doubled.
            var firings = candidate.Token && !entry.OneOrMore && ReferenceEquals(player, words.Doubler) ? 2 : 1;
            if (!candidate.Fires)
            {
                game.Services.Triggers.PendingCount.Should().Be(0, label);
                continue;
            }

            game.Services.Triggers.PendingCount.Should().BeGreaterThan(0, label);
            if (entry.OneOrMore && candidate.Token)
                game.Services.Triggers.PendingCount.Should().Be(firings, label);
            if (sourceLeaves) Leave(game, bearer);
            var moment = Look(game, words, bearer, you, targets, [], board, entrant);
            var offers = words.NothingToAsk || sourceLeaves && words.Subject == "~" && words.Counter == CounterType.PlusOnePlusOne
                ? 0 : firings;
            if (script is not null)
            {
                script.YesNoAsked.Count.Should().Be(asked, "CR 603.5 leaves the question until resolution");
                for (var i = 0; i < offers; i++) script.QueueYesNo(true);
            }
            await game.ResolveAsync();
            if (script is not null) script.YesNoAsked.Count.Should().Be(asked + offers);
            Compare(game, you, words, moment, Capture(game, words), firings);
            if (sourceLeaves || returnsSource && bearer.IsToken && !bearer.IsPresentOnBattlefield) return;
        }
    }
}
