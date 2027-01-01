using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The change the words of a turn change make, read from the words alone, and the check that a creature has it
/// once for each time (CR 613.1f, 613.4c).</summary>
internal sealed record TurnChangeWords(int Power, int Toughness, string[] Keywords)
{
    private const string QuotedWord = "quoted";

    /// <summary>The abilities the words give with a quoted ability each time (CR 113.2c).</summary>
    internal int Gives { get; init; }

    /// <summary>The quoted words, without a period at their end, or null.</summary>
    internal string? Quote { get; init; }

    // The engine holds "one mana of any color" as one mana ability for each colour (CR 605.1a, 105.4).
    internal static int Given(string words) => !words.Contains('"', StringComparison.Ordinal) ? 0
        : words.Contains("mana of any color", StringComparison.Ordinal) ? 5 : 1;

    /// <summary>The words with what stands in quotation marks taken for one item of the list: nothing in it names who
    /// changes or by how much.</summary>
    internal static string Unquote(string words) => Regex.Replace(words, "\"[^\"]*\"", QuotedWord);

    internal static string? Quoted(string words) =>
        Regex.Match(words, "\"([^\"]*)\"") is { Success: true } quoted ? quoted.Groups[1].Value.TrimEnd('.') : null;

    /// <summary>Every ability given for the turn prints as the quote (CR 113.2c): a count alone takes any ability for the
    /// quoted one.</summary>
    internal static void GivenAsQuoted(ContinuousEffectsService effects, string quote)
    {
        var bearer = new CardEntity
        {
            Name = "",
            TypeLine = quote.Contains("his land", StringComparison.Ordinal) ? "Land"
                : quote.Contains("his permanent", StringComparison.Ordinal) ? "Permanent" : "Creature",
        };
        var given = effects.RegisteredEffects.OfType<DefinedEffect>()
            .Where(effect => effect.Def.Duration == DurationDef.UntilEndOfTurn)
            .Select(effect => DefinedEffects.GrantOf(effect)?.Ability.Def)
            .Where(def => def is TriggeredAbilityDef or ActivatedAbilityDef or TapManaDef)
            .ToArray();
        Assert.NotEmpty(given);
        Assert.All(given, def => Assert.Equal(quote, QuotedAbility.PrintGiven(def!, bearer)?.TrimEnd('.')));
    }

    /// <summary>The abilities a permanent has that a quoted sentence can give.</summary>
    internal static int Held(Permanent permanent) =>
        permanent.Abilities.Count(ability => ability is ActivatedAbility or TriggeredAbility or ManaAbility);

    /// <summary>Takes the quoted item out of a list of keywords.</summary>
    internal static string[] Named(string[] list) => [.. list.Where(k => !k.Equals(QuotedWord, StringComparison.OrdinalIgnoreCase))];

    internal static TurnChangeWords Of(string printed)
    {
        var words = Unquote(printed);
        var pt = Regex.Match(words, @"([+-]\d+)/([+-]\d+)");
        var kw = Regex.Match(words, @"\bgains? (.+?) until end of turn");
        return new(pt.Success ? int.Parse(pt.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0,
            pt.Success ? int.Parse(pt.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 0,
            kw.Success ? Named(Regex.Split(kw.Groups[1].Value, ", and |, | and ")) : [])
            { Gives = Given(printed), Quote = Quoted(printed) };
    }

    /// <summary>Reads the creature now; the returned check asserts that it has the change this many times since.</summary>
    internal Action<int> Watch(Permanent creature)
    {
        var (power, toughness) = (creature.GetEffectivePower(), creature.GetEffectiveToughness());
        var had = Keywords.Select(k => CombatAbilities.HasKeyword(creature, k)).ToArray();
        var held = Held(creature);
        return times =>
        {
            if (Gives > 0) Assert.Equal(held + Gives * times, Held(creature));
            if (Quote is not null && times > 0) GivenAsQuoted(creature.ActiveEffects!, Quote);
            Assert.Equal((power + Power * times, toughness + Toughness * times),
                (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
            for (var i = 0; i < Keywords.Length; i++)
                Assert.Equal(had[i] || times > 0, CombatAbilities.HasKeyword(creature, Keywords[i]));
        };
    }

    internal static Permanent Put(TestGame game, Player owner, params CardSubtype[] subtypes) =>
        Put(game, owner, "Fixture Grunt", legendary: false, subtypes);

    internal static Permanent Put(TestGame game, Player owner, string name, bool legendary, params CardSubtype[] subtypes)
    {
        var definition = CardDefinition.Creature(name, "", 1, 4);
        if (legendary) definition.WithSupertype(CardSupertype.Legendary);
        if (subtypes.Length > 0) definition.WithSubtypes(subtypes);
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner));
    }
}

/// <summary>"that creature gets ..." (CR 603.2, 608.2h): each entrant that triggered gets it, and no other permanent.</summary>
internal sealed class TurnChangeThatInstructionGame : TriggerInstructionGame
{
    internal override string Id => "turn-change-that";

    internal override string GameFile => "TurnChangeGames.cs";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is WatchedEntryEventGame or SelfMeetsCreatureInCombatEventGame or ObjectAttackEventGame or AttachedAttackEventGame
            || at is ActionCompletedEventGame && ActionCompletedEventGame.NamesCreature(head)
            || at is WatchedDamageEventGame && WatchedDamageEventGame.NamesCreature(head)
            || at is BlockChangeEventGame && BlockChangeEventGame.NamesOtherCreature(head)
            || at is SelfBecomesTargetEventGame && SelfBecomesTargetEventGame.NamesCreature(head) ? null
            : "CR 603.2, 608.2h: 'that creature' needs a single creature from the event.";

    internal override IReadOnlyList<string> Words =>
    [
        "that creature gets +2/+1 until end of turn", "that creature gains flying until end of turn",
        "that creature gets +1/+1 and gains trample until end of turn", "you may have that creature gain haste until end of turn",
    ];

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (at is SelfMeetsCreatureInCombatEventGame)
            return TurnChangeWords.Of(words).Watch(SelfMeetsCreatureInCombatEventGame.NamedCreature(game, source));
        if (at is AttachedAttackEventGame)
            return TurnChangeWords.Of(words).Watch(AttachedAttackEventGame.NamedCreature(source));
        if (at is SelfBecomesTargetEventGame)
            return TurnChangeWords.Of(words).Watch(SelfBecomesTargetEventGame.Named(game, source));
        if (at is ActionCompletedEventGame completed)
            return TurnChangeWords.Of(words).Watch(completed.Subject(game));
        if (at is BlockChangeEventGame)
        {
            var read = TurnChangeWords.Of(words);
            var named = BlockChangeEventGame.NamedCreatures(game, source, head);
            var board = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>())
                .Select(creature => (Expected: named.Contains(creature), Check: read.Watch(creature))).ToArray();
            return times =>
            {
                if (times != 0) Assert.Equal(times, named.Count);
                foreach (var (expected, check) in board) check(expected && times != 0 ? 1 : 0);
            };
        }
        if (at is WatchedDamageEventGame)
            return TurnChangeWords.Of(words).Watch(WatchedDamageEventGame.NamedCreature(game, source));
        if (at is not ObjectAttackEventGame) return Watch(game, you, source, words);
        var change = TurnChangeWords.Of(words);
        var checks = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Where(creature => creature.IsAttacking()).Select(creature => (Check: change.Watch(creature),
                Matches: head != ObjectAttackEventGame.AtYou
                    || CombatStatus.Of(creature)?.DefendingPlayerOf(creature) == you)).ToArray();
        return times =>
        {
            if (times != 0) Assert.Equal(times, checks.Count(check => check.Matches));
            foreach (var check in checks) check.Check(check.Matches && times != 0 ? 1 : 0);
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var change = TurnChangeWords.Of(words);
        var before = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).ToHashSet();
        return times =>
        {
            var entrants = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Permanent>()
                .Where(card => !before.Contains(card)).ToArray();
            var changed = entrants.Count(card => card.GetEffectivePower() != 1 || card.GetEffectiveToughness() != 4
                || change.Keywords.Any(k => CombatAbilities.HasKeyword(card, k)));
            Assert.Equal(times, changed);
            Assert.All(entrants, card =>
            {
                var has = card.GetEffectivePower() != 1 || card.GetEffectiveToughness() != 4
                    || change.Keywords.Any(k => CombatAbilities.HasKeyword(card, k));
                Assert.Equal((1 + (has ? change.Power : 0), 4 + (has ? change.Toughness : 0)),
                    (card.GetEffectivePower(), card.GetEffectiveToughness()));
                Assert.All(change.Keywords, k => Assert.Equal(has, CombatAbilities.HasKeyword(card, k)));
            });
            Assert.True(source.Zone != ZoneType.Battlefield || source.GetEffectivePower() == 2, "the source is not changed");
        };
    }
}

/// <summary>"target creature gets ..." (CR 603.3d, 608.2b): the chosen creature, another player's where the words allow.
/// </summary>
internal sealed class TurnChangeTargetInstructionGame : TriggerInstructionGame
{
    // More than any event game triggers.
    private const int Spares = 4;

    private readonly PerGame<Permanent[]> _victims = new();

    internal override string Id => "turn-change-target";

    internal override string GameFile => "TurnChangeGames.cs";

    internal override IReadOnlyList<string> Words =>
    [
        "target creature gets +2/+2 until end of turn", "target creature gains flying until end of turn",
        "target creature you control gets +1/+1 and gains trample until end of turn",
        "up to one target creature gains haste until end of turn", "another target creature gets +1/+0 until end of turn",
        "you may have target creature gain double strike until end of turn", "target creature gets -1/-1 until end of turn",
        "two target creatures each get +1/+1 until end of turn", "up to seven target creatures gain flying until end of turn",
        "one or two target creatures you control gain trample until end of turn",
    ];

    private static int Picks(string words) => words.Contains("seven ", StringComparison.Ordinal) ? 7
        : words.Contains("two ", StringComparison.Ordinal) ? 2 : 1;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var counted = CountedBoostWords.Of(words);
        counted?.Arrange(game);
        var excludesSource = words.Contains("another target ", StringComparison.Ordinal);
        if (TargetsAttacker(words))
        {
            game.Script(you).QueueTargetChoice(request =>
            {
                if (excludesSource) Assert.DoesNotContain(source, request.LegalCandidates);
                return [OtherAttacker(game, you, source)];
            });
            return;
        }
        var owner = (counted?.FixedWords ?? words).Contains("you control", StringComparison.Ordinal) ? you : Opponents(game, you)[0];
        var picks = Picks(words);
        var legendary = words.Contains("target legendary creature ", StringComparison.Ordinal);
        var victims = _victims[game] = [.. Enumerable.Range(0, Spares * picks).Select(i => legendary
            ? TurnChangeWords.Put(game, owner, $"Fixture Legend {i}", legendary: true)
            : TurnChangeWords.Put(game, owner))];
        // CR 603.3d: a mutated target restriction still needs a legal answer.
        var other = owner == you ? Opponents(game, you)[0] : you;
        var alternates = Enumerable.Range(0, picks).Select(i => legendary
            ? TurnChangeWords.Put(game, other, $"Fixture Other Legend {i}", legendary: true)
            : TurnChangeWords.Put(game, other)).ToArray();
        foreach (var chosen in victims.Chunk(picks))
            game.Script(you).QueueTargetChoice(offer => [.. chosen.Concat(alternates)
                .Where(offer.LegalCandidates.Contains).Take(picks)]);
    }

    private static bool TargetsAttacker(string words) => words.Contains("target attacking creature ", StringComparison.Ordinal);

    private static Permanent OtherAttacker(TestGame game, Player you, Permanent source) =>
        Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(),
            card => card != source && game.Context(you).Combat?.IsAttacking(card) == true);

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) => Watch(game, you, source, words, head);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Watch(game, you, source, words, head: null);

    private Action<int> Watch(TestGame game, Player you, Permanent source, string words, string? head)
    {
        var count = CountedBoostWords.Of(words);
        var fixedChange = TurnChangeWords.Of(words);
        var castValue = count?.Noun == "that spell's mana value" && head is not null
            ? ValueObjects.ManaCost.Parse(CastSpells.Of(head).Match!.Cost).TotalValue : (int?)null;
        var victims = TargetsAttacker(words) ? [OtherAttacker(game, you, source)] : _victims[game];
        var checks = victims.Select(victim =>
            (count is null ? fixedChange
                : castValue is { } amount ? count.Change(amount) : count.Change(game, you, source, victim)).Watch(victim)).ToArray();
        return times =>
        {
            for (var i = 0; i < checks.Length; i++) checks[i](i < times * Picks(words) ? 1 : 0);
        };
    }
}

/// <summary>"creatures you control get ..." (CR 611.2c): every creature the words pick as it resolves, each time, and no
/// other player's.</summary>
internal sealed class TurnChangeGroupInstructionGame : TriggerInstructionGame
{
    private readonly PerGame<(Permanent[] In, Permanent[] Out)> _board = new();

    internal override string Id => "turn-change-group";

    internal override string GameFile => "TurnChangeGames.cs";

    internal override IReadOnlyList<string> Words =>
    [
        "creatures you control get +1/+1 until end of turn", "creatures you control gain lifelink until end of turn",
        "other creatures you control get +1/+0 and gain trample until end of turn",
        "each creature you control gets +0/+1 until end of turn",
        "you may have creatures you control gain haste until end of turn",
        "Klingons and Warriors you control get +2/+0 and gain trample until end of turn",
        "Mice you control get +1/+0 until end of turn",
        "each creature you control named Fixture Sentry gets +1/+0 until end of turn",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var counted = CountedBoostWords.Of(words);
        counted?.Arrange(game);
        if (words.IndexOf(" get", StringComparison.Ordinal) is > 0 and var action
            && NamedPermanentWitnesses.Name(words[..action]) is { } exact)
        {
            var (match, others) = NamedPermanentWitnesses.Put(game, you, exact);
            _board[game] = ([match], others);
            return;
        }
        var mine = TurnChangeWords.Put(game, you);
        var klingon = TurnChangeWords.Put(game, you, CardSubtype.Klingon);
        var warrior = TurnChangeWords.Put(game, you, CardSubtype.Warrior);
        var theirs = TurnChangeWords.Put(game, Opponents(game, you)[0], CardSubtype.Klingon);
        var subtype = words.StartsWith("other Humans ", StringComparison.Ordinal) ? CardSubtype.Human
            : counted is { CreatureSubtype: { } countedSubtype } && words.StartsWith($"other {counted.Noun} get ", StringComparison.Ordinal)
                ? countedSubtype : (CardSubtype?)null;
        if (subtype is { } sharing)
        {
            // The source must share the type, so removing "other" changes the board in a mutation game.
            game.Services.Effects.Register(TypeEffects.AddSubtype(source, sharing));
            TurnChangeWords.Put(game, you, sharing);
            TurnChangeWords.Put(game, Opponents(game, you)[0], sharing);
            var creatures = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.Creatures())
                .Where(creature => creature != source).ToArray();
            var match = creatures.Where(creature => creature.Controller == you && creature.HasSubtype(sharing)).ToArray();
            _board[game] = (match, creatures.Except(match).ToArray());
            return;
        }
        _board[game] = words switch
        {
            var text when text.StartsWith("Mice ", StringComparison.Ordinal) =>
                ([TurnChangeWords.Put(game, you, CardSubtype.Mouse)], [mine, klingon, warrior, theirs,
                    TurnChangeWords.Put(game, Opponents(game, you)[0], CardSubtype.Mouse)]),
            var text when text.StartsWith("Klingons ", StringComparison.Ordinal) => ([klingon, warrior], [mine, theirs]),
            var text when text.StartsWith("each other Hero ", StringComparison.Ordinal) =>
                ([TurnChangeWords.Put(game, you, CardSubtype.Hero)], [mine, klingon, warrior, theirs,
                    TurnChangeWords.Put(game, Opponents(game, you)[0], CardSubtype.Hero)]),
            _ => ([mine, klingon, warrior], [theirs]),
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var change = TurnChangeWords.Of(words);
        change = CountedBoostWords.Of(words)?.Change(game, you, source) ?? change;
        var (changed, left) = _board[game];
        var subject = words.StartsWith("you may have ", StringComparison.Ordinal) ? words["you may have ".Length..] : words;
        if (subject.StartsWith("other attacking creatures ", StringComparison.Ordinal))
        {
            var combat = game.Context(you).Combat;
            var attackers = you.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(permanent => permanent != source && combat?.AttackOf(permanent) is not null).ToArray();
            left = [.. left, .. changed.Except(attackers)];
            changed = attackers;
        }
        var inside = changed.Select(change.Watch).ToArray();
        var outside = left.Select(change.Watch).ToArray();
        // "Other" leaves the source out; a source that left is no permanent to look at.
        var itself = source.IsPresentOnBattlefield
            && (subject.StartsWith("other ", StringComparison.Ordinal) || subject.StartsWith("each other ", StringComparison.Ordinal))
            ? change.Watch(source) : null;
        return times =>
        {
            foreach (var check in inside) check(times);
            foreach (var check in outside) check(0);
            itself?.Invoke(0);
        };
    }
}
