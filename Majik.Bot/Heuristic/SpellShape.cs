using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Bot.Heuristic;

/// <summary>Whose permanents a group instruction changes, and which of them.</summary>
internal sealed record SpellGroup(SpellGroup.Members Who, ManaColor? Color = null, CardType? Type = null, CardSubtype? Subtype = null)
{
    public enum Members { Yours, Opponents, Anyones, Attacking, YourAttacking, Blocking }

    /// <summary>Whether a permanent is in the group now (CR 611.2c, read with the current
    /// characteristics, CR 613).</summary>
    public bool HasMember(GameContext ctx, Player self) =>
        ctx.AllPlayers.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>().Any(p =>
            CurrentTypes.IsCreature(p)
            && Who switch
            {
                Members.Yours => ReferenceEquals(p.Controller, self),
                Members.Opponents => !ReferenceEquals(p.Controller, self),
                Members.Attacking => ctx.Combat?.IsAttacking(p) == true,
                Members.YourAttacking => ReferenceEquals(p.Controller, self) && ctx.Combat?.IsAttacking(p) == true,
                Members.Blocking => ctx.Combat?.IsBlocking(p) == true,
                _ => true,
            }
            && (Color is not { } color || (p.ActiveEffects?.EffectiveColors(p) ?? CardColors.GetColors(p)).Contains(color))
            && (Type is not { } type || CurrentTypes.HasType(p, type))
            && (Subtype is not { } subtype || CurrentTypes.HasSubtype(p, subtype)));
}

/// <summary>
/// #6454 — an instant, sorcery or Aura every instruction of which is read: what it
/// aims at its targets, which groups it changes, and whether it also does something
/// that works whoever its targets are. Read from the card's Oracle text, as
/// <see cref="TargetEffect"/> is. A sentence this does not know (a drawback, a cast
/// trigger of the spell, an alternative way to cast it) leaves the whole card
/// unread, so the bot keeps casting it as before.
/// </summary>
/// <param name="Aims">An instruction acts on a target.</param>
/// <param name="Groups">The groups its other instructions change.</param>
/// <param name="AlsoDoes">It draws, creates a token or does another thing for its caster.</param>
/// <param name="Lasts">An aimed help outlives the turn (a counter, an Aura).</param>
internal sealed record SpellShape(bool Aims, IReadOnlyList<SpellGroup> Groups, bool AlsoDoes, bool Lasts)
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static Regex Rx(string pattern) => new(pattern, Options);

    private const string Keyword =
        "(?:flying|first strike|double strike|trample|lifelink|vigilance|haste|deathtouch|reach|menace|indestructible|hexproof|fear|intimidate|protection from [a-z]+)";
    private const string Keywords = Keyword + "(?:(?:, and |, | and )" + Keyword + ")*";
    private const string Plus = @"\+(?:\d+|x)/\+(?:\d+|x)";
    private const string Minus = @"-(?:\d+|x)/-(?:\d+|x)";
    private const string Get = @"gets? (?:an additional )?";
    private const string Helped = "(?:(?:" + Get + Plus + ")(?: and (?:gains?|has|have) " + Keywords + ")?"
        + "|(?:gains?|has|have) " + Keywords + "(?: and " + Get + Plus + ")?)";
    // A number of targets, "another", and the noun phrase of a creature.
    private const string Many = @"(?:(?:up to \w+|any number of|one or two) )?(?:(?:another|other) )?";
    private const string HelpedCreature = "(?:" + Many + @"target (?:[a-z-]+ )?creatures?(?: you control)?(?: each)?|it|that creature|they|those creatures)";
    // A harmful instruction aimed at the caster's own permanent is meant: not read.
    private const string Harmed = Many + @"target (?:(?!\byou (?:control|own)\b|\band\b|\bthen\b|\bgraveyard\b)[a-z0-9 ,'/-])+?";

    private static readonly Regex Reminder = Rx(@"\s*\([^)]*\)");
    private static readonly Regex SentenceBreak = Rx(@"(?<=\.)\s+");
    private static readonly Regex Aimed = Rx(@"\btargets?\b|\benchanted creature\b");

    // Lines that do nothing by themselves as the spell resolves.
    private static readonly Regex Neutral = Rx(@"^(?:flash|split second|convoke|delve|improvise|this spell can't be countered"
        + @"|choose (?:one|two|one or both|one or more)(?: —)?|(?:flashback|buyback|kicker|affinity for)\b.*"
        + @"|this spell costs \{[^}]+\} less to cast\b.*|enchant [a-z ]+|(?:it|they) can't be regenerated)$");

    private static readonly Regex[] HelpUntilEndOfTurn =
    [
        Rx("^" + HelpedCreature + " (?:also )?" + Helped + " until end of turn$"),
        Rx("^until end of turn, " + HelpedCreature + " " + Helped + "$"),
        Rx("^untap (?:them|" + HelpedCreature + ")$"),
        Rx("^" + HelpedCreature + " can't be blocked(?: this turn)?$"),
        Rx("^regenerate " + HelpedCreature + "$"),
    ];

    private static readonly Regex[] HelpThatLasts =
    [
        Rx(@"^put (?:a|an|one|two|three|four|x|\d+) \+1/\+1 counters? on (?:each of )?" + HelpedCreature + "$"),
        Rx(@"^enchanted creature (?:gets " + Plus + "(?: and has " + Keywords + ")?|has " + Keywords + ")$"),
    ];

    private static readonly Regex[] Harm =
    [
        Rx("^(?:destroy|exile|tap) " + Harmed + "$"),
        Rx("^return " + Harmed + " to (?:its|their) owners?'?s? hands?$"),
        Rx("^" + Many + @"target creatures?(?: an opponent controls| you don't control)? (?:each )?gets? " + Minus + " until end of turn$"),
        Rx("^" + Many + @"target creatures?(?: an opponent controls| you don't control)? can't (?:block|attack|attack or block)(?: this turn)?$"),
        Rx(@"^~ deals (?:\d+|x) damage to (?:any target|" + Harmed + ")$"),
        Rx(@"^counter target [a-z0-9 ,]*spell(?: unless its controller pays [{}a-z0-9]+)?$"),
        Rx(@"^enchanted creature (?:gets " + Minus + "|can't (?:attack|block|attack or block)|doesn't untap during its controller's untap step)$"),
    ];

    private static readonly Regex Group = Rx(
        @"^(?:until end of turn, )?(?:(?<opponents>creatures your opponents control)|(?<all>all creatures)"
        + @"|(?<attacking>attacking creatures)(?<attackingYours> you control)?|(?<blocking>blocking creatures)"
        + @"|(?:(?<filter>[a-z]+) )?creatures you control|(?<tribe>[a-z]+) you control)"
        + @" (?<what>(?:" + Helped + "|" + Get + Minus + @"))(?: until end of turn)?$");

    private static readonly Regex Also = Rx(@"^(?:draw (?:a|one|two|three|\d+) cards?|(?:scry|surveil) \d+|you gain \d+ life|investigate"
        + @"|create (?:a|an|one|two|three|\d+) [a-z0-9/ ,-]*tokens?(?: with [a-z ,]+)?)$");

    private static readonly ConcurrentDictionary<string, SpellShape?> Cache = new();

    /// <summary>The shape of <paramref name="card"/>; null when it is not an instant,
    /// a sorcery or an Aura, or an instruction of it is not read.</summary>
    public static SpellShape? Of(ICard card)
    {
        var aura = card.HasType(CardType.Enchantment) && card.HasSubtype(CardSubtype.Aura);
        if (!aura && !card.HasType(CardType.Instant) && !card.HasType(CardType.Sorcery)) return null;
        return Cache.GetOrAdd(card.Name, static name => Read(name));
    }

    private static SpellShape? Read(string name)
    {
        var oracle = Majik.Bot.Search.SharedCardData.Repo.GetByName(name)?.OracleText;
        if (string.IsNullOrEmpty(oracle)) return null;

        var aims = false;
        var also = false;
        var lasts = false;
        var groups = new List<SpellGroup>();
        var sentences = Reminder.Replace(oracle, "").Replace('’', '\'').Replace('−', '-').Replace(name, "~")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(line => SentenceBreak.Split(line.TrimStart('•', ' ')))
            .Select(s => s.TrimEnd('.'))
            .Where(s => s.Length > 0);
        foreach (var sentence in sentences)
        {
            if (Neutral.IsMatch(sentence)) continue;
            var lasting = HelpThatLasts.Any(r => r.IsMatch(sentence));
            if (Also.IsMatch(sentence)) also = true;
            else if (lasting || HelpUntilEndOfTurn.Any(r => r.IsMatch(sentence)) || Harm.Any(r => r.IsMatch(sentence)))
            {
                // "Untap them" follows up on whatever an earlier sentence named.
                aims |= Aimed.IsMatch(sentence);
                lasts |= lasting;
            }
            else if (ReadGroup(sentence) is { } group) groups.Add(group);
            else return null;
        }
        return aims || groups.Count > 0 ? new SpellShape(aims, groups, also, lasts) : null;
    }

    private static SpellGroup? ReadGroup(string sentence)
    {
        var match = Group.Match(sentence);
        if (!match.Success) return null;
        // A change until end of turn says so at one end or the other.
        if (!sentence.Contains("until end of turn", StringComparison.OrdinalIgnoreCase)) return null;
        if (match.Groups["opponents"].Success) return new SpellGroup(SpellGroup.Members.Opponents);
        if (match.Groups["all"].Success) return new SpellGroup(SpellGroup.Members.Anyones);
        if (match.Groups["attacking"].Success)
            return new SpellGroup(match.Groups["attackingYours"].Success ? SpellGroup.Members.YourAttacking : SpellGroup.Members.Attacking);
        if (match.Groups["blocking"].Success) return new SpellGroup(SpellGroup.Members.Blocking);

        // "Creatures you control", narrowed by a colour, a card type or a creature type.
        var yours = new SpellGroup(SpellGroup.Members.Yours);
        if (match.Groups["filter"] is { Success: true, Value: var filter })
        {
            if (Enum.TryParse<ManaColor>(filter, ignoreCase: true, out var color) && color is not (ManaColor.Generic or ManaColor.Colorless))
                return yours with { Color = color };
            if (filter.Equals("artifact", StringComparison.OrdinalIgnoreCase)) return yours with { Type = CardType.Artifact };
            return Tribe(filter) is { } one ? yours with { Subtype = one } : null;
        }
        if (match.Groups["tribe"] is { Success: true, Value: var plural })
            return (Tribe(plural) ?? Tribe(plural.TrimEnd('s'))) is { } tribe ? yours with { Subtype = tribe } : null;
        return yours;
    }

    private static CardSubtype? Tribe(string word) =>
        !int.TryParse(word, out _) && Enum.TryParse<CardSubtype>(word, ignoreCase: true, out var subtype) ? subtype : null;
}
