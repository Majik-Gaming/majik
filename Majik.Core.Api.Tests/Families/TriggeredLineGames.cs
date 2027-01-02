using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Api.Tests.Families.TriggeredEffects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// A triggered line as a game must play it, worked out from its printed words alone: which event fires it, which objects it
/// names and what happens to them. Nothing here reads the frame or the engine's filters, so a game that passes says the
/// frame did what the words say (#6296).
/// </summary>
internal sealed partial record TriggeredWords(string Trigger, string Subject, int Power, int Toughness,
    IReadOnlyList<string> Keywords, CounterType? Counter, int Counters, IReadOnlyList<CombatRestriction> Restrictions)
{
    public (int MinimumPower, int Draws)? UpkeepIf { get; init; }
    public int? SelfEntryMinimumPower { get; init; }
    public (int MinimumLands, TriggeredCreatureToken Token)? UpkeepLandToken { get; init; }

    public TriggeredCastPower? CastPower { get; init; }

    public (int Power, int Toughness)? BaseSize { get; init; }

    /// <summary>Whether the words count the source's own entry: "~ enters", and "~ or another [noun] enters".</summary>
    public bool EntersItself => Trigger.Contains("~ enters", StringComparison.Ordinal)
        || Trigger.StartsWith("Whenever ~ or ", StringComparison.Ordinal) && Trigger.Contains(" enter", StringComparison.Ordinal);

    public bool EntersUntapped => Trigger == "When ~ enters untapped";

    /// <summary>Whether the change lasts only while the ability's source is there.</summary>
    public bool WhileSource { get; init; }

    // CR 702.3b. This is permission to attack, not a change to the creature's keywords.
    public bool IgnoresDefender { get; init; }

    /// <summary>The player whose Doubling Season doubles the counters put on their permanents (CR 614.1).</summary>
    public Player? Doubler { get; init; }

    /// <summary>The cards the controller draws (CR 121.1); the words name no permanent.</summary>
    public int Draws { get; init; }

    public bool Optional { get; init; }

    /// <summary>The life the controller gains (CR 119.3); the words name no permanent.</summary>
    public int Gains { get; init; }
    public bool GainsPerAttacker { get; init; }

    public TriggeredCreatureToken? Token { get; init; }

    /// <summary>Whether the words change a player's hand, library or life, not a permanent.</summary>
    public bool ChangesAPlayer => Draws > 0 || Gains > 0 || Loses > 0 || YouLose > 0 || Damage > 0 || DamageCountsSourceCounters || Dealt is not null
        || Discards > 0 || Mills > 0 || Looks.Count > 0 || Own is TargetLifeLossEffectGame;

    /// <summary>The cards the controller discards, or all they hold when fewer (CR 701.9, 609.3).</summary>
    public int Discards { get; init; }

    /// <summary>The discard is printed before the draw, so an empty hand discards nothing (CR 608.2c, 609.3).</summary>
    public bool DiscardsFirst { get; init; }

    /// <summary>The cards the controller mills (CR 701.17).</summary>
    public int Mills { get; init; }

    /// <summary>The scries and surveils of the controller, in order, as "scry 2" (CR 701.22, 701.25). The scripted seats keep
    /// nothing on top: a surveil puts what it looked at into the graveyard.</summary>
    public IReadOnlyList<string> Looks { get; init; } = [];

    /// <summary>Whether the named permanents are destroyed (CR 701.8a), or exiled (<see cref="Exiles"/>).</summary>
    public bool Destroys { get; init; }

    /// <summary>The named permanents are exiled and not destroyed (CR 701.13a).</summary>
    public bool Exiles { get; init; }

    /// <summary>The named permanents are exiled and their cards return (CR 400.7), at once or at the next end step
    /// (CR 603.7a), under your control or their owner's.</summary>
    public (bool Later, bool Yours)? Blinks { get; init; }

    /// <summary>Whether the named permanents go to their owners' hands (CR 400.3).</summary>
    public bool Returns { get; init; }

    /// <summary>Whether "you may" has nothing to offer as the ability resolves, so that it is not asked (CR 608.2d).</summary>
    public bool NothingToAsk { get; init; }

    /// <summary>How many the controller chooses as the ability resolves (CR 608.2d); 0 when the words choose none.</summary>
    public int Chooses { get; init; }

    internal static bool ExcludesEnchantedCreature(string subject) =>
        subject.Contains("other than enchanted creature", StringComparison.Ordinal);

    /// <summary>The life each opponent of the controller loses (CR 119.3).</summary>
    public int Loses { get; init; }

    /// <summary>The life the controller loses (CR 119.3).</summary>
    public int YouLose { get; init; }

    /// <summary>The damage the source deals to each opponent of the controller (CR 120.3a).</summary>
    public int Damage { get; init; }

    /// <summary>The tokens that are copies the controller creates (CR 707.2): how many of one trigger, and of what: the
    /// source ("~"), the permanent that entered ("it") or the target the subject names.</summary>
    public (int Count, bool Entrant)? Copies { get; init; }
    public bool CopiesForOriginalController { get; init; }

    [GeneratedRegex(@"^(?:(?<may>you may )?create|(?<controller>its controller|that creature's controller) creates) "
        + @"(?:(?<one>a) token that's a copy|two tokens that are copies) of (?<of>.+?)(?:, except (?:it|the token) isn't legendary)?$")]
    private static partial Regex Copy();

    /// <summary>The damage the source deals to one recipient the words name (CR 120.1); an X nothing announced is 0
    /// (CR 107.3m).</summary>
    public (int Amount, string To)? Dealt { get; init; }
    public bool DealsSourcePower { get; init; }
    public bool DamageCountsSourceCounters { get; init; }

    [GeneratedRegex(@"^(?<may>you may have )?(?:~|it) deals? (?<n>\d+|X) damage to "
        + @"(?<to>any target|you|them|that player|defending player|(?:another |up to one )?target .+)$")]
    private static partial Regex Dealing();

    /// <summary>The predefined tokens the controller creates (CR 111.10).</summary>
    public (string Name, int Count, bool Tapped)? Made { get; init; }

    /// <summary>The Clue of "investigate" after other predefined tokens (CR 701.16a).</summary>
    public (string Name, int Count, bool Tapped)? Investigated { get; init; }

    [GeneratedRegex(@"^(?<who>each opponent loses|you lose) (?<n>\d+) life$")]
    private static partial Regex Lose();

    [GeneratedRegex(@"^(?:~|it) deals (?<n>\d+) damage to each opponent$")]
    private static partial Regex Deals();

    // CR 111.4, 111.10: of the predefined tokens these lines make, only the Walker states a name.
    private static string Named(string token) => token == "Walker" ? token : token + " Token";

    [GeneratedRegex(@"^(?:you )?create (?<n>a|two) (?<tapped>tapped )?(?<name>Treasure|Food|Powerstone|Map|Clue|Shard|Walker|Junk|Blood|Lander) tokens?$")]
    private static partial Regex Makes();

    // CR 608.2c: the parts of a joined sentence, each a draw, life gained or lost, a discard, a mill, a scry or surveil,
    // damage from the source, or a counter, a keyword grant or tokens.
    [GeneratedRegex(@"(?:, and |, then |, |\. Then |\. | and )(?=(?i:you |each |draw|discard|mill|gain|lose|scry|surveil|create|investigate|put |~ can't |(?:it|~) deals |exile (?:(?:up to one )?target card from a graveyard|all graveyards|each opponent's graveyard)))|, then (?=[^,.]+ get \+)")]
    private static partial Regex Joins();

    [GeneratedRegex(@"^(?<who>each opponent |each player (?=loses )|you |)(?:(?<draw>draws?|discard|mill) (?<n>a|two|three|four|five) cards?"
        + @"|(?<life>gains?|loses?) (?<n>\d+) life|(?<look>scry|surveil) (?<n>\d+))$", RegexOptions.IgnoreCase)]
    private static partial Regex Part();

    private static TriggeredWords? Buried(string trigger, string effect) =>
        TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<ExileGraveyardCardsEffectGame>());

    // Null for words that are not two or more of those parts. A bare verb has the subject before it, which is you.
    private static TriggeredWords? Joined(string trigger, string effect)
    {
        var parts = Joins().Split(effect);
        if (parts.Length < 2) return null;
        var words = new TriggeredWords(trigger, "", 0, 0, [], null, 0, []);
        foreach (var part in parts)
        {
            var lower = SliceInfo.Lower(part);
            if (Buried(trigger, lower) is { } buried) { words = words with { Own = buried.Own, OwnWords = buried.OwnWords, Optional = buried.Optional }; continue; }
            if (Puts().IsMatch(lower) || lower.StartsWith("it gains ", StringComparison.Ordinal))
            {
                var step = Of($"{trigger}, {lower}.");
                words = words with
                {
                    Subject = step.Subject, Counter = step.Counter, Counters = step.Counters, Keywords = step.Keywords,
                    Quote = step.Quote,
                };
                continue;
            }
            if (words is { Draws: > 0, Subject.Length: 0 } && Changes().Match(part) is { Success: true } pump
                && pump.Groups["p"].Success && !pump.Groups["kw"].Success)
            {
                words = words with { Subject = pump.Groups["subject"].Value,
                    Power = Signed(pump.Groups["p"]), Toughness = Signed(pump.Groups["t"]) };
                continue;
            }
            if (Restricts().IsMatch(lower))
            {
                var step = Of($"{trigger}, {lower}.");
                words = words with { Subject = step.Subject, Restrictions = step.Restrictions };
                continue;
            }
            if (lower == "investigate")
            {
                words = words.Made is null ? words with { Made = ("Clue Token", 1, false) }
                    : words with { Investigated = ("Clue Token", 1, false) };
                continue;
            }
            if (Makes().Match(lower) is { Success: true } made)
            {
                words = words with { Made = (Named(made.Groups["name"].Value), made.Groups["n"].Value == "a" ? 1 : 2,
                    made.Groups["tapped"].Success) };
                continue;
            }

            if (TriggeredCreatureToken.Read(lower) is { } token) { words = words with { Token = token }; continue; }
            // CR 120.1, 608.2c: the source's damage beside a counter or tokens. Damage beside changes of seats alone has its own game.
            if (Deals().Match(lower) is { Success: true } deals && TriggeredEffectGame.Reading(trigger, effect) is null)
            {
                words = words with { Damage = words.Damage + Number(deals) };
                continue;
            }
            if (words.Dealt is null && Dealing().Match(lower) is { Success: true } dealing && dealing.Groups["to"].Value == "you"
                && !dealing.Groups["may"].Success && TriggeredEffectGame.Reading(trigger, effect) is null)
            {
                words = words with { Dealt = (Number(dealing), "you") };
                continue;
            }
            if (Part().Match(part) is not { Success: true } m) return TriggeredEffectGame.Reading(trigger, effect);
            var who = m.Groups["who"].Value.ToLowerInvariant();
            var n = m.Groups["n"].Value switch { "a" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5,
                var digits => int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) };
            var verb = m.Groups["draw"].Value.ToLowerInvariant();
            if (verb.StartsWith("draw", StringComparison.Ordinal)) words = words with { Draws = words.Draws + n };
            else if (verb == "discard") words = words with { Discards = words.Discards + n, DiscardsFirst = words.Draws == 0 };
            else if (verb == "mill") words = words with { Mills = words.Mills + n };
            else if (m.Groups["look"].Success)
                words = words with { Looks = [.. words.Looks, $"{m.Groups["look"].Value.ToLowerInvariant()} {n}"] };
            else if (m.Groups["life"].Value.StartsWith("gain", StringComparison.OrdinalIgnoreCase)) words = words with { Gains = words.Gains + n };
            else if (who == "each opponent ") words = words with { Loses = words.Loses + n };
            else if (who == "each player ") words = words with { Loses = words.Loses + n, YouLose = words.YouLose + n };
            else words = words with { YouLose = words.YouLose + n };
        }

        return words;
    }

    [GeneratedRegex(@"^(?<counter>put .+? counters? on (?:~|this creature))(?:\. Then |, then )"
        + @"(?:~|this creature|it) deals damage equal to its power to (?<to>any target|target player|target opponent)$")]
    private static partial Regex JoinedPowerDamage();

    [GeneratedRegex(@"^(?<counter>put .+? \+1/\+1 counters? on ~)(?:\. Then |, then )"
        + @"(?:~|it) deals damage equal to the number of \+1/\+1 counters on it to each opponent$")]
    private static partial Regex JoinedCounterDamage();

    // The source's printed name has already been normalised by the whole-card game (CR 201.5).
    [GeneratedRegex(@"^(?<exile>(?:you may )?exile .+?) until (?:~|it) leaves the battlefield(?<rider>$|\. .+$)")]
    private static partial Regex SourceBoundExile();

    [GeneratedRegex(@"^(?<may>you may )?(?<verb>destroy|exile) "
        + @"(?<subject>all [a-z]+(?: and [a-z]+)*|(?:another |up to (?:one|two|three) (?:other )?|one or two |two |three )?target .+?)(?:\. (?:It|They) can't be regenerated)?$")]
    private static partial Regex Destroy();

    [GeneratedRegex(@"^(?<may>you may )?exile (?<subject>(?:another |up to one (?:other )?)?target .+?)(?:, then return|\. Return) "
        + @"(?:it|that card) to the battlefield under (?<under>its owner's|your) control(?<later> at the beginning of the next end step)?$")]
    private static partial Regex ExileAndReturn();

    [GeneratedRegex(@"^(?<may>you may )?return (?<subject>(?!.*\b(?:cards?|spells?)\b).+?) to (?:its|their) owner(?:'s|s') hands?$")]
    private static partial Regex Return();

    // "a creature you control", "another permanent you control", "two lands you control": chosen and not targeted.
    [GeneratedRegex(@"^(?:up to )?(?<count>a|an|another|two|three) (?<noun>(?!.*\btarget).+ you control)$")]
    private static partial Regex Choice();

    private static int Number(Match match) =>
        int.Parse(match.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);

    private const string OtherPlayerCycles = "Whenever a player cycles a card";

    private const string EntersAndJoined = @"When ~ enters and whenever "
        + @"(?:an opponent draws a card except the first one they draw in each of their draw steps|you draw your third card each turn"
        + @"|you cast [^,]+? spell(?: with mana value [^,]+)?)";

    [GeneratedRegex(@"^(?:[^—]+? — )?(?<trigger>(?:When|Whenever) ~ (?:enters or attacks|enters or dies|enters or is put into a graveyard from the battlefield|enters(?: untapped)?|attacks for the first time each turn|attacks|dies"
        + @"|is put into a graveyard from the battlefield"
        + @"|blocks a creature|deals combat damage to (?:a player|an opponent|a creature))"
        + @"|When you cycle this card"
        + @"|Whenever you expend \d+"
        + @"|" + LifeGainEventGame.Head + @"|" + LifeGainEventGame.OpponentHead
        + @"|" + PlayerDiscardsEventGame.YouDiscard + @"|" + PlayerDiscardsEventGame.OpponentDiscards
        + @"|" + PlayerDiscardsEventGame.AnyoneDiscards
        + @"|" + GraveyardDepartureEventGame.Head
        + @"|" + ActionCompletedEventGame.Surveil + @"|" + ActionCompletedEventGame.ScryOrSurveil
        + @"|" + ActionCompletedEventGame.Explore + @"|" + ActionCompletedEventGame.Connive
        + @"|" + TriggeredLineGames.SacrificeHead + @"[^,]+"
        + @"|Whenever (?:you cast|(?:an opponent|a player) casts) [^.]+? spell(?: each turn| with one or more targets| that targets [^,]+| with mana value [^,]+)?"
        + @"|Whenever (?:you draw|an opponent draws|a player draws) (?:a card(?: except the first one they draw in each of their draw steps)?|(?:your|their) (?:second|third|fourth|fifth) card each turn)"
        + @"|" + EntersAndJoined
        + @"|" + TriggeredLineGames.DepartureHead
        + @"|Whenever (?:enchanted|equipped) creature (?:attacks|deals (?:combat )?damage to (?:a player|an opponent))"
        + @"|" + OtherPlayerCycles
        + @"|Whenever you cycle (?:a|another) card"
        + @"|When(?:ever)? [^,]+ becomes tapped"
        + @"|" + TriggeredLineGames.BecomesTargeted
        + @"|When(?:ever)? (?:~ or )?(?:an?|another|one or more) [^,]+? enters?(?: under (?:your|an opponent's) control)?"
        + @"|Whenever one or more goaded creatures attack"
        + @"|Whenever you attack(?: with (?:one|two|three|four|five) or more [^,]+)?"
        + @"|Whenever an opponent attacks with creatures"
        + @"|Whenever one or more [^,]+ you control attack"
        + @"|Whenever one or more creatures you control with [^,]+ attack"
        + @"|Whenever (?:an?|one or more) [^,]+? you control(?: with [a-z]+)? deals? combat damage to (?:a player|an opponent)"
        + @"|" + WatchedCombatDamageEventGame.HitsYou
        + @"|" + WatchedEntersOrAttacksEventGame.Head
        + @"|Whenever one or more creatures attack"
        + @"|At the beginning of (?:your upkeep|your draw step|your end step|your first main phase|combat on your turn|each upkeep|each player's upkeep|each combat|each player's (?:draw|end) step)), (?<effect>.+)(?:\.|(?<=\."")|(?<=\.'""))$")]
    private static partial Regex Line();

    [GeneratedRegex(@"^put (?<n>a|an|one|two|three|four|five) (?<kind>[^ ]+(?: strike)?) counters? on (?!each of up to X |.+ for each )(?<subject>.+)$")]
    private static partial Regex Puts();

    [GeneratedRegex(@"^(?:you )?draw (?<n>a|two|three|four|five) cards?$")]
    private static partial Regex Draw();

    [GeneratedRegex(@"^you (?<may>may )?gain (?<n>\d+) life(?<perAttacker> for each attacking creature)?$")]
    private static partial Regex Gain();

    [GeneratedRegex(@"^(?<subject>.+?) (?<what>can't attack or block|can't be blocked|can't block) this turn$")]
    private static partial Regex Restricts();

    [GeneratedRegex(@"(?:\. It| and it) gains ")]
    private static partial Regex GrantAfterChange();

    [GeneratedRegex(@"^(?<subject>.+?) (?:gets? (?<p>[+-]\d+)/(?<t>[+-]\d+)(?: and gains? (?<kw>.+?))?|gains? (?<kw>.+?))"
        + @" (?:until end of turn|for as long as .+)$")]
    private static partial Regex Changes();

    [GeneratedRegex(@"^if (?<if>[^,]+), (?<rest>.+)$")]
    private static partial Regex InterveningIf();

    /// <summary>The words of a canonical line: the source is "~".</summary>
    public static TriggeredWords Of(string line)
    {
        var once = line.EndsWith(GraveyardReturnTriggerInAGameTests.Once, StringComparison.Ordinal);
        if (once) line = line[..^GraveyardReturnTriggerInAGameTests.Once.Length];
        var read = Read(line);
        return once ? read with { OncePerTurn = true } : read;
    }

    public bool OncePerTurn { get; init; }

    private static TriggeredWords Read(string line)
    {
        var m = Line().Match(line);
        if (!m.Success) throw new NotSupportedException($"The games cannot play '{line}'.");
        var trigger = m.Groups["trigger"].Value;
        // The splitter keeps the space before reminder text it takes out before the full stop (#6046).
        var effect = m.Groups["effect"].Value.TrimEnd();
        if (DepartureInstructionGame.Reading(trigger, effect) is { } departure) return departure;
        // CR 118.12: the game pays, and then plays what follows "If you do" as the line's instruction.
        if (Paid().Match(effect) is { Success: true } paid)
        {
            var instruction = Of($"{trigger}, {paid.Groups["then"].Value}.");
            if (paid.Groups["mana"].Success) return instruction with { Pays = paid.Groups["mana"].Value };
            if (paid.Groups["sacrifice"].Success) return instruction with { SacrificesToPay = paid.Groups["sacrifice"].Value };
            var amount = paid.Groups["amount"].Value;
            var count = amount is "an" or "another" ? 1 : Array.IndexOf(CostDef.TapPermanents.CountWords, amount) + 1;
            return instruction with { TapsToPay = (count, paid.Groups["noun"].Value, amount == "another" || paid.Groups["other"].Success) };
        }
        if (KinshipEffectGame.Reads(effect)
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<KinshipEffectGame>()) is { } kinship)
            return kinship;
        if (LookAndTakePhrase.HasFallback(effect)
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<LookAndTakeEffectGame>()) is { } take)
            return take;
        if (effect.StartsWith("you may look at the top ", StringComparison.OrdinalIgnoreCase)
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<TopOrderEffectGame>()) is { } privateLook)
            return privateLook;
        if (effect == "you may draw a card")
            return new(trigger, "", 0, 0, [], null, 0, []) { Draws = 1, Optional = true };
        if (trigger == "At the beginning of your upkeep" && TriggeredUpkeepIf.Read(effect) is { } upkeep)
            return new(trigger, "", 0, 0, [], null, 0, []) { UpkeepIf = upkeep };
        if (trigger == "When ~ enters" && TriggeredUpkeepIf.Read(effect) is { Draws: 1 } entry)
            return new(trigger, "", 0, 0, [], null, 0, []) { SelfEntryMinimumPower = entry.MinimumPower };
        if (trigger == "At the beginning of your upkeep" && TriggeredUpkeepIf.ReadLandToken(effect) is { } landToken)
            return new(trigger, "", 0, 0, [], null, 0, []) { UpkeepLandToken = landToken };
        // CR 603.4: an intervening "if". The game makes it true before the event and reads the rest as the instruction;
        // its false side is TriggerConditionsOnCardsInAGameTests'.
        if (InterveningIf().Match(effect) is { Success: true } asked && TriggeredIfWitness.Knows(asked.Groups["if"].Value))
            return Of($"{trigger}, {asked.Groups["rest"].Value}.") with { If = asked.Groups["if"].Value };
        if (QuotedGrant().Match(effect) is { Success: true } lent)
        {
            var lasting = TurnChangeWords.Unquote(lent.Groups["rest"].Value) + " until end of turn";
            var read = Of($"{trigger}, {lasting}.");
            return read with
            {
                Keywords = TurnChangeWords.Named([.. read.Keywords]),
                Quote = TurnChangeWords.Quoted(lent.Groups["rest"].Value),
            };
        }
        if (effect.StartsWith("~ has base power and toughness ", StringComparison.Ordinal)
            && effect.EndsWith(" until end of turn", StringComparison.Ordinal)
            && InstructionGame.ReadBaseSize(effect) is { } size)
            return new(trigger, "~", 0, 0, [], null, 0, []) { BaseSize = size };
        if (InterpretBoost(trigger, effect) is { } boost) return boost;
        // A later instruction can name the entrants. The creation itself is no permanent subject.
        if (effect.StartsWith("create ", StringComparison.Ordinal)
            && TriggeredEffectGame.Reading(trigger, effect) is { } creation) return creation;
        if (trigger == "Whenever you cast a creature spell" && TriggeredCastPower.Read(effect) is { } castPower)
            return new(trigger, "~", 0, 0, [], CounterType.PlusOnePlusOne, castPower.Counters, []) { CastPower = castPower };
        if (Copy().Match(effect) is { Success: true } copy)
        {
            var of = copy.Groups["of"].Value;
            var entrant = of is "that creature" or "that artifact" or "it" && trigger.Contains(" enter", StringComparison.Ordinal)
                && !trigger.Contains("~ enters", StringComparison.Ordinal);
            return new(trigger, of is "~" or "it" ? "~" : of, 0, 0, [], null, 0, [])
            {
                Copies = (copy.Groups["one"].Success ? 1 : 2, entrant), Optional = copy.Groups["may"].Success,
                CopiesForOriginalController = copy.Groups["controller"].Success,
            };
        }
        if ((effect.Contains("that creature", StringComparison.OrdinalIgnoreCase)
                || effect.EndsWith(" untap it", StringComparison.OrdinalIgnoreCase))
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<PermanentRiderEffectGame>())
                is { } bound) return bound;
        if (GrantAfterChange().Match(effect) is { Success: true, Index: > 0 } addsKeyword)
        {
            var putOn = Of($"{trigger}, {effect[..addsKeyword.Index]}.");
            var grant = Of($"{trigger}, it gains {effect[(addsKeyword.Index + addsKeyword.Length)..]}.");
            return putOn with { Keywords = grant.Keywords };
        }
        if (JoinedCounterDamage().Match(effect) is { Success: true } counts)
            return Of($"{trigger}, {counts.Groups["counter"].Value}.") with { DamageCountsSourceCounters = true };
        if (JoinedPowerDamage().Match(effect) is { Success: true } power)
            return Of($"{trigger}, {power.Groups["counter"].Value}.") with
            {
                Dealt = (0, power.Groups["to"].Value), DealsSourcePower = true,
            };
        if ((effect.Contains(". Then if ", StringComparison.Ordinal) || effect.Contains(". If ", StringComparison.Ordinal))
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<ConditionalStepEffectGame>())
                is { } conditional) return conditional;
        if (trigger is WatchedCombatDamageEventGame.HitsYou or WatchedEntersOrAttacksEventGame.Head
            && TriggeredEffectGame.Reading(trigger, effect) is { } incoming) return incoming;
        if (SourceBoundExile().Match(effect) is { Success: true } held)
        {
            var exile = held.Groups["exile"].Value;
            var rider = held.Groups["rider"].Value;
            if (rider.StartsWith(". Create ", StringComparison.Ordinal)
                && Makes().Match(SliceInfo.Lower(rider[2..])) is { Success: true } madeToken)
                return Of($"{trigger}, {exile}.") with
                {
                    WhileSource = true, Made = (Named(madeToken.Groups["name"].Value),
                        madeToken.Groups["n"].Value == "a" ? 1 : 2, madeToken.Groups["tapped"].Success),
                };
            return Of($"{trigger}, {exile}{rider}.") with { WhileSource = true };
        }
        if (LookAssignmentsObserver.Reads(effect)
            && TriggeredEffectGame.Reading(trigger, effect) is { } assignments) return assignments;
        if (TimedTopPlayEffectGame.HasLeadingCounter(effect)
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<TimedTopPlayEffectGame>()) is { } timed)
            return timed;
        if (effect.Contains(". Then ~ deals ", StringComparison.Ordinal)
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<RemovalThenGroupDamageEffectGame>())
                is { } swept) return swept;
        if (Joined(trigger, effect) is { } joined) return joined;
        if (CountedDamageEffectGame.Reading(trigger, effect) is { } countedDamage) return countedDamage;
        if (Dealing().Match(effect) is { Success: true } dealing)
            return new(trigger, "", 0, 0, [], null, 0, [])
            {
                Dealt = (dealing.Groups["n"].Value == "X" ? 0 : Number(dealing), dealing.Groups["to"].Value),
                Optional = dealing.Groups["may"].Success,
            };
        if (ExileAndReturn().Match(effect) is { Success: true } blink)
            return new(trigger, blink.Groups["subject"].Value, 0, 0, [], null, 0, [])
                { Blinks = (blink.Groups["later"].Success, blink.Groups["under"].Value == "your"), Optional = blink.Groups["may"].Success };
        // A card of a graveyard is no permanent: these words are read before the removals of the battlefield.
        if (Buried(trigger, effect) is { } exiling) return exiling;
        if (effect.EndsWith(". Copy it. You may cast the copy", StringComparison.Ordinal)
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<ExileThenCastCopyEffectGame>())
                is { } copiedCard) return copiedCard;
        // CR 608.2c: "destroy target ... and you gain N life" is both.
        if (effect.Contains(" from a graveyard. If it was ", StringComparison.Ordinal)
            && TriggeredEffectGame.Reading(trigger, effect) is { } graveyardBranch) return graveyardBranch;
        if ((effect.StartsWith("destroy ", StringComparison.Ordinal) || effect.StartsWith("exile ", StringComparison.Ordinal))
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<GroupRemovalEffectGame>()) is { } group)
            return group;
        if (Destroy().Match(effect) is { Success: true } destroy)
        {
            var subject = destroy.Groups["subject"].Value;
            var life = Regex.Match(subject, @"(?: and you gain|\. You gain) (?<n>\d+) life$");
            return new(trigger, life.Success ? subject[..life.Index] : subject, 0, 0, [], null, 0, [])
                { Destroys = true, Exiles = destroy.Groups["verb"].Value == "exile", Optional = destroy.Groups["may"].Success, Gains = life.Success ? Number(life) : 0 };
        }
        if (Return().Match(effect) is { Success: true } back)
        {
            var subject = back.Groups["subject"].Value;
            var may = back.Groups["may"].Success;
            if (Choice().Match(subject) is { Success: true } chosen)
            {
                var count = chosen.Groups["count"].Value;
                var noun = count == "another" ? "other " + chosen.Groups["noun"].Value : chosen.Groups["noun"].Value;
                return new(trigger, noun, 0, 0, [], null, 0, [])
                    { Returns = true, Optional = may, Chooses = count switch { "two" => 2, "three" => 3, _ => 1 } };
            }
            return new(trigger, subject, 0, 0, [], null, 0, []) { Returns = true, Optional = may };
        }
        if (Restricts().Match(effect) is { Success: true } restrict)
        {
            CombatRestriction[] what = restrict.Groups["what"].Value switch
            {
                "can't be blocked" => [CombatRestriction.CannotBeBlocked],
                "can't block" => [CombatRestriction.CannotBlock],
                _ => [CombatRestriction.CannotAttack, CombatRestriction.CannotBlock],
            };
            // CR 608.2c. In two sentences "It" names the object just changed, even after an entry.
            var subject = restrict.Groups["subject"].Value;
            if (subject.EndsWith(". It", StringComparison.Ordinal) || subject.EndsWith(" and", StringComparison.Ordinal))
                return Of($"{trigger}, {subject[..^4]}.") with { Restrictions = what };
            return new(trigger, subject, 0, 0, [], null, 0, what);
        }
        if (effect.Contains(" and prevent all ", StringComparison.Ordinal)
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All.OfType<TurnDamageEffectGame>())
                is { } turnShield) return turnShield;
        var optional = effect.StartsWith("you may put ", StringComparison.Ordinal);
        if (Puts().Match(optional ? effect["you may ".Length..] : effect) is { Success: true } put)
        {
            var n = put.Groups["n"].Value switch { "two" => 2, "three" => 3, "four" => 4, "five" => 5, _ => 1 };
            var kind = put.Groups["kind"].Value;
            // A marker is named by its word alone (CR 122.1): the games take it from the words, not from the engine's table.
            var counter = PutCountersEffectFamily.CounterOf(kind)
                ?? (kind.All(char.IsAsciiLetterLower)
                    ? new CounterType(char.ToUpperInvariant(kind[0]) + kind[1..])
                    : throw new NotSupportedException($"The games have no {kind} counter."));
            return new(trigger, put.Groups["subject"].Value, 0, 0, [], counter, n, []) { Optional = optional };
        }
        const string permission = " can attack this turn as though it didn't have defender";
        if (effect.EndsWith(permission, StringComparison.Ordinal))
            return new(trigger, effect[..^permission.Length], 0, 0, [], null, 0, []) { IgnoresDefender = true };
        if (Draw().Match(effect) is { Success: true } draw)
        {
            var n = draw.Groups["n"].Value;
            return new(trigger, "", 0, 0, [], null, 0, []) { Draws = n == "a" ? 1 : LineText.NumberOf(n) };
        }
        if (Gain().Match(effect) is { Success: true } gain)
            return new(trigger, "", 0, 0, [], null, 0, []) {
                Gains = int.Parse(gain.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture),
                GainsPerAttacker = gain.Groups["perAttacker"].Success,
                Optional = gain.Groups["may"].Success,
            };
        if (Lose().Match(effect) is { Success: true } lose)
            return new(trigger, "", 0, 0, [], null, 0, [])
            {
                Loses = lose.Groups["who"].Value == "you lose" ? 0 : Number(lose),
                YouLose = lose.Groups["who"].Value == "you lose" ? Number(lose) : 0,
            };
        if (Deals().Match(effect) is { Success: true } deals)
            return new(trigger, "", 0, 0, [], null, 0, []) { Damage = Number(deals) };
        if (PredefinedTokenWords.Read(effect == "you may investigate" ? "investigate" : effect) is { Investigate: true } investigation)
            return new(trigger, "", 0, 0, [], null, 0, [])
                { Made = (investigation.Name, investigation.Count, false), Optional = effect == "you may investigate" };
        if (Makes().Match(effect) is { Success: true } made)
            return new(trigger, "", 0, 0, [], null, 0, []) { Made = (Named(made.Groups["name"].Value),
                made.Groups["n"].Value == "a" ? 1 : 2, made.Groups["tapped"].Success) };
        if (TriggeredCreatureToken.Read(effect) is { } token)
            return new(trigger, "", 0, 0, [], null, 0, []) { Token = token };
        if (effect.StartsWith("you may have ", StringComparison.Ordinal)
            && TriggeredEffectGame.Reading(trigger, effect, TriggeredEffectGame.All
                .Where(game => game is PlayersDiscardEffectGame or MillTriggeredEffectGame or PlayerSacrificesEffectGame))
                is { } optionalInstruction) return optionalInstruction;
        // CR 603.5: "you may have S get ..." is the same change, chosen as the ability resolves.
        var mayHave = effect.StartsWith("you may have ", StringComparison.Ordinal);
        if (mayHave) effect = effect["you may have ".Length..];
        // A chosen protection is no keyword to watch by name (CR 608.2d): its own game reads it.
        var picksProtection = effect.Contains(" gains protection from ", StringComparison.Ordinal)
            && effect.Contains(" of your choice", StringComparison.Ordinal);
        if (picksProtection || Changes().Match(effect) is not { Success: true } change)
            return TriggeredEffectGame.Reading(trigger, effect)
                ?? throw new NotSupportedException($"The games cannot play '{effect}'.");
        var keywords = change.Groups["kw"].Success ? Regex.Split(change.Groups["kw"].Value, ", and |, | and ") : [];
        return new(trigger, change.Groups["subject"].Value, Signed(change.Groups["p"]), Signed(change.Groups["t"]), keywords,
            null, 0, []) { WhileSource = effect.Contains(" for as long as ", StringComparison.Ordinal), Optional = mayHave };
    }

    // A change that gives a quoted ability, the duration before it or behind.
    [GeneratedRegex("^(?:until end of turn, )?(?<rest>[^.\"]+? gains? (?:[^.\"]*and )?\"[^\"]*\")(?: until end of turn)?$")]
    private static partial Regex QuotedGrant();

    /// <summary>Whether the words give a quoted ability (CR 113.2c).</summary>
    public bool Gives => Quote is not null;

    /// <summary>The quoted words the ability given has, or null.</summary>
    public string? Quote { get; init; }

    [GeneratedRegex(@"^you may (?:pay (?<mana>(?:\{[^}]+\})+)|tap (?<amount>[a-z]+)(?<other> other)? untapped (?<noun>[^.]+) you control|sacrifice (?<sacrifice>[^.]+))\. If you do, (?<then>.+)$")]
    private static partial Regex Paid();

    /// <summary>The mana the words ask "you" to pay as the ability resolves, or null.</summary>
    public string? Pays { get; init; }

    /// <summary>The untapped permanents the printed line asks the payer to tap (CR 118.12).</summary>
    internal (int Count, string Noun, bool ExcludesSource)? TapsToPay { get; init; }

    internal string? SacrificesToPay { get; init; }

    private static int Signed(Group group) =>
        group.Success ? int.Parse(group.Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
}

/// <summary>One game of one triggered line: a board of creatures that differ in what a line can ask of them, the source's
/// event, and every permanent compared before and after the ability resolves.</summary>
internal static partial class TriggeredLineGames
{
    internal const string BecomesTargeted = "Whenever ~ becomes the target of a spell or ability";

    private const string Wurm = "Craw Wurm";
    private const string Angel = "Serra Angel";
    private const string Changeling = "Universal Automaton";
    private const string Bear = "Grizzly Bears";
    private const string Legend = "Isamaru, Hound of Konda";
    private const string Enchantment = "Nyxborn Courser";
    private const string SecondLegend = "Yargle, Glutton of Urborg";
    private const string Sturdy = "Colossal Dreadmaw";
    private const string Flier = "Wind Drake";
    private const string Land = "Forest";

    /// <summary>The creatures each player has beside the source.</summary>
    internal sealed record Board(IReadOnlyList<Permanent> Yours, IReadOnlyList<Permanent> Theirs)
    {
        public TestGame? Game { get; init; }

        public static Board Of(TestGame game, Player you, Player foe) => new(Fill(game, you), Fill(game, foe)) { Game = game };

        internal static IReadOnlyList<Permanent> Fill(TestGame game, Player player)
        {
            var cards = new[] { Wurm, Angel, Changeling, Bear, Legend, Enchantment, Bear, Bear, SecondLegend, Sturdy, Flier, Land }
                .Select(name => (Permanent)game.Place(player, name)).ToArray();
            using (game.Game.EnterScope())
            {
                cards[6].Counters.Add(CounterType.PlusOnePlusOne, 1);
                EffectDef.GrantKeywords.GrantTo(cards[7], "Toxic");
            }
            foreach (var card in cards) card.ClearSummoningSickness();
            return cards;
        }
    }

    // Lands for several firings, and a yes for each payment: more than any line's event makes.
    internal static void Fund(TestGame game, Player you, string price, bool queueAnswers = true)
    {
        foreach (Match symbol in Regex.Matches(price, @"\{([^}/]+)(?:/[^}]+)?\}"))
        {
            var (land, count) = symbol.Groups[1].Value switch
            {
                "W" => ("Plains", 1), "U" => ("Island", 1), "B" => ("Swamp", 1), "R" => ("Mountain", 1), "G" => ("Forest", 1),
                "C" => ("Wastes", 1),
                var generic => ("Wastes", int.Parse(generic, System.Globalization.CultureInfo.InvariantCulture)),
            };
            for (var i = 0; i < count * 100; i++) game.Place(you, land);
        }
        if (queueAnswers)
            for (var i = 0; i < 120; i++) game.Script(you).QueueYesNo(true);
    }

    internal static void FundTaps(TestGame game, Player you, int count, string noun)
    {
        // A genuine choice, even when the source itself could pay or leaves before the trigger.
        for (var i = 0; i <= count; i++) TapNouns.Fodder(game, you, noun, i);
        game.Script(you).QueueYesNo(true);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TestGame, List<Majik.Core.Events.PermanentSacrificedEvent>>
        SacrificePayments = [];

    private static void FundSacrifice(TestGame game, Player you, string noun, bool keepGroupWitnesses = false)
    {
        foreach (var fodder in SacrificePriceFixture.Fund(game, you, noun, 8))
            if (keepGroupWitnesses) game.Script(you).QueueChoice(_ => [fodder]);
        for (var i = 0; i < 8; i++) game.Script(you).QueueYesNo(true);
        SacrificePriceFixture.Observe(game);
        SacrificePayments.Add(game, game.Record<Majik.Core.Events.PermanentSacrificedEvent>());
    }

    private sealed record State(int Power, int Toughness, string Keywords, int Counters, string Restrictions, bool IgnoresDefender,
        int Marked, object Ref, int Given);

    // The line's keywords, and those a changed reading could give instead.
    private static IEnumerable<string> Watched(TriggeredWords words) =>
        words.Keywords.Concat(["Flying", "Trample", "Vigilance", "Haste", "Reach", "Lifelink", "Menace"]).Distinct(StringComparer.OrdinalIgnoreCase);

    private static State Read(TestGame game, Permanent p, TriggeredWords words) => new(p.GetEffectivePower(),
        p.GetEffectiveToughness(),
        string.Join(",", Watched(words).Select(k => CombatAbilities.HasKeyword(p, k))),
        words.Counter is { } counter ? p.Counters.Count(counter) : 0,
        string.Join(",", words.Restrictions.Select(r => game.Services.Effects.HasRestriction(p, r))),
        game.Services.Effects.CanIgnoreDefender(p), p.MarkedDamage, p.Ref, words.Gives ? TurnChangeWords.Held(p) : 0);

    /// <summary>Every permanent's state and every seat's hand, library and life, at one moment.</summary>
    private sealed record Snap(Dictionary<Permanent, State> States, Snapshot Seats, int[] Damage, int Looked,
        IReadOnlyList<Permanent>? Tapped, int Sacrifices);

    // The scries and surveils of a game, from the first time the game is looked at.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TestGame, List<(Player Who, string Look)>> LooksOf = [];

    private static List<(Player Who, string Look)> Looked(TestGame game) => LooksOf.GetValue(game, static watched =>
    {
        var looks = new List<(Player Who, string Look)>();
        watched.Services.EventBus.Subscribe<Majik.Core.Events.KeywordActionEvent>(e =>
        {
            var action = e.Action.ToLowerInvariant();
            if (action is "scry" or "surveil") looks.Add((e.Player, $"{action} {e.Amount}"));
        });
        return looks;
    });

    private static Snap Capture(TestGame game, TriggeredWords words)
    {
        var seats = Snapshot.Of(game);
        words.Own?.Observe(game, seats);
        var states = game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .ToDictionary(p => p, p => Read(game, p, words));
        return new(states, seats,
            // The damage dealt to each seat's opponents this turn: what tells damage from lost life.
            [.. game.Players.Select(player => game.Services.TurnState.DamageDealtToOpponents(player))], Looked(game).Count,
            words.TapsToPay is null ? null : states.Keys.Where(p => p.IsTapped).ToArray(),
            SacrificePayments.TryGetValue(game, out var sacrifices) ? sacrifices.Count : 0);
    }

    /// <summary>The words that pick objects, as a test reads them. Every word must be one of these, so a filter the games
    /// do not know fails them and is never passed over.</summary>
    internal static bool Picks(string words, Permanent p, Permanent? source, Player you, IReadOnlyCollection<Permanent> attackers,
        Player? defender = null)
    {
        // "nonland, nontoken permanent": the comma joins two adjectives of one noun.
        if (!EventCounterGames.MatchesPrintedName(p, ref words)) return false;
        var rest = Regex.Replace(words, @"\b(non\w+), (?=non)", "$1 ");
        // "A and/or B" of several targets: each one is one of the two.
        rest = Regex.Replace(rest.Replace(" and/or ", " or ", StringComparison.Ordinal),
            @"\b(artifact|enchantment|creature|land|planeswalker)s\b", "$1");
        if (rest.StartsWith("all ", StringComparison.Ordinal))
            rest = rest[4..].Replace(" and ", " or ", StringComparison.Ordinal);
        bool Take(string pattern)
        {
            var found = Regex.IsMatch(rest, pattern);
            if (found) rest = Regex.Replace(rest, pattern, " ").Trim();
            return found;
        }

        var ok = true;
        if (Take(@"\bthat entered (?:the battlefield )?this turn\b"))
            ok &= you.Game?.Services.TurnState.DidEnterThisTurn(p) == true;
        if (Take(@"\byou control\b")) ok &= ReferenceEquals(p.Controller, you);
        if (PrintedBaseSize.Of(rest) is { } size && Take(PrintedBaseSize.Words))
            ok &= size.Matches(PrintedBaseSize.LayerBoundary(you.Game!), p);
        if (Take(@"\b(defending player|that player) controls\b")) ok &= ReferenceEquals(p.Controller, defender);
        if (Take(@"\byou own\b")) ok &= ReferenceEquals(p.Owner, you);
        if (Take(@"\bnonenchantment\b")) ok &= !p.HasType(CardType.Enchantment);
        // No seat of these games has a teammate, so every other controller is an opponent (CR 102.2).
        if (Take(@"\b(an opponent controls|your opponents control|you don't control)\b")) ok &= !ReferenceEquals(p.Controller, you);
        if (Take(@"\bwithout flying\b")) ok &= !CombatAbilities.HasKeyword(p, "Flying");
        if (Take(@"\bwith flying\b")) ok &= CombatAbilities.HasKeyword(p, "Flying");
        if (Take(@"\bwith toxic\b")) ok &= CombatAbilities.HasKeyword(p, "Toxic");
        if (Take(@"\bwith deathtouch\b")) ok &= CombatAbilities.HasKeyword(p, "Deathtouch");
        if (Regex.Match(rest, @"\bwith power (\d+) or (greater|less)\b") is { Success: true } power)
        {
            var n = int.Parse(power.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            ok &= power.Groups[2].Value == "greater" ? p.GetEffectivePower() >= n : p.GetEffectivePower() <= n;
            Take(@"\bwith power \d+ or (greater|less)\b");
        }
        if (Take(@"\bwith a \+1/\+1 counter on (it|them)\b")) ok &= p.Counters.Count(CounterType.PlusOnePlusOne) > 0;
        if (Take(@"\bwith a counter on (it|them)\b")) ok &= p.Counters.Count(CounterType.PlusOnePlusOne) > 0;
        if (Take(@"\bwith counters on (it|them)\b")) ok &= p.Counters.Count(CounterType.PlusOnePlusOne) > 0;
        if (Take(@"\bother than enchanted creature\b") && source is not null)
        {
            var host = source.IsPresentOnBattlefield ? source.AttachedTo
                : Hosts.TryGetValue(source, out var last) ? last : null;
            ok &= !ReferenceEquals(p, host);
        }
        if (Take(@"\b(other|another)\b")) ok &= !ReferenceEquals(p, source);
        if (Take(@"\battacking or blocking\b")) ok &= p.IsAttacking() || p.IsBlocking();
        else if (Take(@"\battacking\b")) ok &= attackers.Contains(p);
        if (Take(@"\bartifact (?=creatures?\b)")) ok &= p.HasType(CardType.Artifact);
        if (Take(@"\bhistoric\b"))
            ok &= p.GetEffectiveSupertypes().Contains(CardSupertype.Legendary)
                || CurrentCharacteristics.HasType(p, CardType.Artifact) || p.GetEffectiveSubtypes().Contains(CardSubtype.Saga);
        if (Take(@"\blegendary\b")) ok &= p.HasEffectiveSupertype(CardSupertype.Legendary);
        if (Regex.Match(rest, @"\b(white|blue|black|red|green) or (white|blue|black|red|green)\b") is { Success: true } hues)
        {
            ok &= hues.Groups.Values.Skip(1).Any(hue => p.GetEffectiveColors().Contains(Enum.Parse<ManaColor>(hue.Value, ignoreCase: true)));
            Take(@"\b(white|blue|black|red|green) or (white|blue|black|red|green)\b");
        }
        foreach (var hue in new[] { "white", "blue", "red", "green" })
            if (Take($@"\b{hue}\b")) ok &= p.GetEffectiveColors().Contains(Enum.Parse<ManaColor>(hue, ignoreCase: true));
        if (Regex.Match(rest, @"\bnon-(\w+)\b") is { Success: true } non)
        {
            ok &= !p.GetEffectiveSubtypes().Contains(Subtype(non.Groups[1].Value));
            Take(@"\bnon-\w+\b");
        }
        if (Regex.Match(rest, @"\bwith (toughness|mana value) (\d+) or (greater|less)\b") is { Success: true } bound)
        {
            var n = int.Parse(bound.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            var value = bound.Groups[1].Value == "toughness" ? p.GetEffectiveToughness() : p.GetEffectiveManaValue();
            ok &= bound.Groups[3].Value == "greater" ? value >= n : value <= n;
            Take(@"\bwith (toughness|mana value) \d+ or (greater|less)\b");
        }
        if (Take(@"\bnonland\b")) ok &= !p.HasType(CardType.Land);
        if (Take(@"\bnonbasic\b")) ok &= !p.HasEffectiveSupertype(CardSupertype.Basic);
        if (Take(@"\bnoncreature\b")) ok &= !p.HasType(CardType.Creature);
        if (Take(@"\bnonblack\b")) ok &= !p.GetEffectiveColors().Contains(ManaColor.Black);
        if (Take(@"\bnonartifact\b")) ok &= !p.HasType(CardType.Artifact);
        if (Take(@"\bnontoken\b")) ok &= !p.IsToken;
        if (Take(@"\bblack\b")) ok &= p.GetEffectiveColors().Contains(ManaColor.Black);
        if (Take(@"\btoken\b")) ok &= p.IsToken;
        // "artifact, enchantment, or land" and "Vampire, Werewolf, or Zombie": any one of the list.
        if (Regex.Match(rest, @"\b(\w+), (\w+),? or (\w+)\b") is { Success: true } list)
        {
            ok &= list.Groups.Values.Skip(1).Any(word => IsA(p, word.Value));
            Take(@"\b\w+, \w+,? or \w+\b");
        }
        const string types = "(artifact|creature|enchantment|land|planeswalker)";
        if (Regex.Match(rest, $@"\b{types} or {types}\b(?! creature)") is { Success: true } kinds)
        {
            ok &= IsA(p, kinds.Groups[1].Value) || IsA(p, kinds.Groups[2].Value);
            Take($@"\b{types} or {types}\b");
        }
        if (Take(@"\btapped\b")) ok &= p.IsTapped;
        if (Take(@"\bartifact\b(?! creature)")) ok &= p.HasType(CardType.Artifact);
        if (Take(@"\benchantment\b(?! creature)")) ok &= p.HasType(CardType.Enchantment);
        if (Take(@"\benchanted creature or enchantment creature\b")) ok &= p.HasType(CardType.Creature) && p.HasType(CardType.Enchantment);
        if (Take(@"\benchantment (?=creature\b)")) ok &= p.HasType(CardType.Enchantment);
        if (Take(@"\bcreature or Vehicle\b")) ok &= p.HasType(CardType.Creature) || p.GetEffectiveSubtypes().Contains(CardSubtype.Vehicle);
        if (Regex.Match(rest, @"\bthat's an? (\w+) or an? (\w+)\b") is { Success: true } either)
        {
            ok &= p.GetEffectiveSubtypes().Contains(Subtype(either.Groups[1].Value))
                || p.GetEffectiveSubtypes().Contains(Subtype(either.Groups[2].Value));
            Take(@"\bthat's an? \w+ or an? \w+\b");
        }
        // "Klingons and Warriors": a permanent of either subtype is one of the group.
        if (Regex.Match(rest, @"\b([A-Z]\w+) and ([A-Z]\w+)\b") is { Success: true } pair)
        {
            ok &= p.GetEffectiveSubtypes().Contains(Subtype(pair.Groups[1].Value))
                || p.GetEffectiveSubtypes().Contains(Subtype(pair.Groups[2].Value));
            Take(@"\b[A-Z]\w+ and [A-Z]\w+\b");
        }
        if (Regex.Match(rest, @"\b(\w+) or (\w+)\b") is { Success: true } one)
        {
            ok &= p.GetEffectiveSubtypes().Contains(Subtype(one.Groups[1].Value))
                || p.GetEffectiveSubtypes().Contains(Subtype(one.Groups[2].Value));
            Take(@"\b\w+ or \w+\b");
        }
        if (Take(@"\blands?\b")) ok &= p.HasType(CardType.Land);
        if (Take(@"\b(creatures|creature)\b")) ok &= p.HasType(CardType.Creature);
        Take(@"\b(permanents|permanent|each|all)\b");
        foreach (var word in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            ok &= p.GetEffectiveSubtypes().Contains(Subtype(word));
        return ok;
    }

    private static bool IsA(Permanent p, string word) =>
        Enum.TryParse<CardType>(word, ignoreCase: true, out var type) ? p.HasType(type)
            : p.GetEffectiveSubtypes().Contains(Subtype(word));

    private static CardSubtype Subtype(string word)
    {
        var singular = word switch { "Elves" or "Elve" => "Elf", "Wolves" => "Wolf", "Dwarves" => "Dwarf", _ => word };
        if (Enum.TryParse<CardSubtype>(singular, out var type)) return type;
        if (AffectedGroupFamily.SubtypeByPlural(word) is { } plural) return plural;
        if (singular.EndsWith('s') && Enum.TryParse(singular[..^1], out type)) return type;
        throw new NotSupportedException($"The games do not know the word '{word}'.");
    }

    private static bool IsTargeted(string subject) => Regex.IsMatch(subject, @"\btargets?\b");

    private static bool IsSource(string subject) => subject is "~" or "it";

    private static bool IsHost(string subject) => subject is "enchanted creature" or "enchanted permanent"
        or "enchanted artifact" or "equipped creature";

    // How many targets the subject has, and the words that pick them.
    private static (int Count, string Filter) TargetNoun(string subject)
    {
        var at = Regex.Match(subject, @"\btargets?\b ?");
        var before = subject[..at.Index];
        return (Regex.IsMatch(before, @"\bseven\b") ? 7 : Regex.IsMatch(before, @"\bsix\b") ? 6
                : Regex.IsMatch(before, @"\bfour\b") ? 4 : Regex.IsMatch(before, @"\bthree\b") ? 3
                : Regex.IsMatch(before, @"\btwo\b") ? 2 : 1,
            $"{(Regex.IsMatch(before, @"\b(other|another)\b") ? "other " : "")}{subject[(at.Index + at.Length)..]}".Trim());
    }

    /// <summary>The objects the ability is to target: of yours when the words say so or need an attacker, else of the
    /// other player's, which shows the words reach across the table. Null for a line with no target.</summary>
    private static Permanent[]? Chosen(TriggeredWords words, Board board, Permanent? source, Player you, Player? defender = null)
    {
        var subject = words.Subject;
        if (words.Dealt is not null || words.Chooses > 0 || !IsTargeted(subject)) return null;
        var (count, filter) = TargetNoun(subject);
        // A doubled count is seen only on the doubler's own permanent.
        var yours = Regex.IsMatch(filter, @"\byou (control|own)\b|\battacking\b")
            || words.Doubler == you && !Regex.IsMatch(filter,
                @"\b(an opponent controls|your opponents control|you don't control|defending player controls|that player controls)\b");
        var pool = yours ? board.Yours : board.Theirs;
        // One the change leaves on the battlefield where there is one, so that its power is seen.
        if (words.Destroys || words.Returns || words.Blinks is not null || words.Copies is not null || words.Own is { Aims: true }
            || count > 1 || Regex.IsMatch(filter, @"\btoken\b"))
        {
            var enchantmentCreature = filter.Contains("enchantment creature", StringComparison.Ordinal);
            var first = Gallery(board.Game!, board.Yours[0].Controller!, enchantmentCreature);
            var second = Gallery(board.Game!, board.Theirs[0].Controller!, enchantmentCreature);
            pool = [.. pool, .. yours ? first : second];
        }
        var picked = pool.Where(p => p.Zone == ZoneType.Battlefield && Picks(filter, p, source, you, pool.ToArray(), defender))
            .OrderBy(p => p.GetEffectiveToughness() + words.Toughness <= 0)
            // The first eligible creature can already have both the printed keyword and its mutation.
            .ThenBy(p => words.Keywords.Count > 0 && TriggeredWords.ExcludesEnchantedCreature(subject)
                && Watched(words).Any(k => CombatAbilities.HasKeyword(p, k)))
            .Take(count).ToArray();
        // "Up to seven" and "one or two" take what there is.
        if (Regex.IsMatch(subject, @"^(one or two|up to \w+|each of up to \w+) ")) picked.Should().NotBeEmpty($"the board holds what '{subject}' can name");
        else picked.Should().HaveCount(count, $"the board holds what '{subject}' can name");
        return picked;
    }

    // CR 115.1, 601.2c: a destroy or copy line may target exactly what its words pick. Each side holds one of every kind the words
    // tell apart, and the candidates offered are compared with the words' pick as the choice is made.
    private static void Target(TestGame game, Player you, TriggeredWords words, Permanent[]? targets, Func<Permanent?> source,
        Player? defender = null)
    {
        if (words.Dealt is not null) AimDamage(game, you, words, source);
        if (words.Chooses > 0)
        {
            Choose(game, you, words, source);
            return;
        }
        if (targets is null) return;
        // A change of this turn asks the offered set too, but for attackers: the combat is not declared yet.
        var changes = (words.Power != 0 || words.Toughness != 0 || words.Keywords.Count > 0 || words.Gives
                || words.Restrictions.Count > 0)
            && !words.Subject.Contains("attacking", StringComparison.Ordinal);
        var boundedCounters = words.Counter is not null && words.Subject.StartsWith("each of up to ", StringComparison.Ordinal);
        if (!words.Destroys && !words.Returns && words.Blinks is null && words.Copies is null && words.Own is not { Aims: true }
            && !changes && !boundedCounters)
        {
            game.Script(you).QueueTargets(targets);
            return;
        }

        var (count, filter) = TargetNoun(words.Subject);
        // Kept, not thrown: the engine is in the middle of putting the ability on the stack. Compare asks for them.
        var wrong = Offers.GetOrCreateValue(game);
        game.Script(you).OtherTargets = request =>
        {
            var board = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>()).ToList();
            var attackers = filter.Contains("attacking", StringComparison.Ordinal)
                ? board.Where(permanent => permanent.IsAttacking()).ToArray() : [];
            var expected = board.Where(p => Picks(filter, p, source(), you, attackers, defender)).ToList();
            var offered = request.LegalCandidates.OfType<Permanent>().ToList();
            if (request.LegalCandidates.Count != offered.Count || !offered.ToHashSet().SetEquals(expected))
                wrong.Add($"'{words.Subject}' offered {Names(offered)} and can target exactly {Names(expected)}");
            return [.. request.LegalCandidates.OfType<Permanent>().OrderByDescending(targets.Contains).Take(count)];
        };
    }

    private static readonly ConditionalWeakTable<TestGame, List<string>> Offers = [];

    private static readonly ConditionalWeakTable<TestGame, List<Permanent>> Picked = [];

    // CR 608.2d: as the ability resolves the controller is offered exactly what the words pick, and takes those of Picked. A
    // source that is one of them is offered too, and is taken only when nothing else is left.
    private static void Choose(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var wrong = Offers.GetOrCreateValue(game);
        var picked = Picked.GetOrCreateValue(game);
        // More than the words take, so that a choice is asked: exactly as many as they take are returned without one.
        Gallery(game, you);
        foreach (var cost in new[] { "{W}", "{U}", "{B}", "{R}", "{G}" })
        {
            var hue = CardDefinition.Creature("Fixture Hue " + cost[1], cost, 1, 1).Build();
            game.Place(you, (Card)DefinitionBuild.Build(hue, you));
            game.Place(you, (Card)DefinitionBuild.Build(hue, you));
        }
        // "a red or green enchantment you control": one of each colour.
        if (words.Subject.Contains("enchantment", StringComparison.Ordinal))
            foreach (var cost in new[] { "{W}", "{U}", "{B}", "{R}", "{G}" })
                game.Place(you, (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Hex " + cost[1], cost).Build(), you));
        for (var i = 0; i < words.Chooses; i++)
            game.Script(you).QueueFromBattlefield(offered =>
            {
                var board = game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>()).ToList();
                var expected = board.Where(p => Picks(words.Subject, p, source(), you, board) && !picked.Contains(p)).ToList();
                var shown = offered.OfType<Permanent>().ToList();
                if (!shown.ToHashSet().SetEquals(expected))
                    wrong.Add($"'{words.Subject}' offered {Names(shown)} and may return exactly {Names(expected)}");
                var one = shown.OrderBy(p => ReferenceEquals(p, source())).First();
                picked.Add(one);
                return one;
            });
    }

    private static string Names(IEnumerable<Permanent> permanents) =>
        string.Join(", ", permanents.Select(p => p.Name).Order(StringComparer.Ordinal));

    // The Aura is on a creature of its owner, or it would not stay (CR 704.5m).
    private static Permanent[] Gallery(TestGame game, Player owner, bool enchantmentCreature = false)
    {
        var made = new List<Permanent>();
        Permanent Put(CardDefinition definition)
        {
            made.Add((Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition, owner)));
            return made[^1];
        }
        CardDefinitionBuilder Creature(string name, string cost, int power, int toughness) =>
            CardDefinition.Creature("Fixture " + name, cost, power, toughness);

        var bear = Put(Creature("Bear", "{1}{G}", 2, 2).Build());
        Put(Creature("Giant", "{4}{G}{G}", 6, 6).Build());
        Put(Creature("Sprite", "{B}", 1, 1).WithKeyword("Flying").Build());
        Put(Creature("Sleeper", "{2}{R}", 3, 3).Build()).Tap();
        Put(Creature("Token", "", 1, 1).Build()).IsToken = true;
        Put(Creature("Golem", "{3}", 3, 3).WithType(CardType.Artifact).Build());
        if (enchantmentCreature) Put(Creature("Enchantment Creature", "{1}{W}", 2, 2).WithType(CardType.Enchantment).Build());
        foreach (var kind in new[] { "Angel", "Vampire", "Werewolf", "Zombie", "Wall", "Goblin", "Merfolk", "Sliver" })
            Put(Creature(kind, "{2}{W}", 2, 2).WithSubtype(Enum.Parse<CardSubtype>(kind)).Build());
        Put(CardDefinition.Artifact("Fixture Trinket", "{1}").Build());
        Put(CardDefinition.Artifact("Fixture Engine", "{6}").Build());
        Put(CardDefinition.Enchantment("Fixture Charm", "{1}{W}").Build());
        Put(CardDefinition.Planeswalker("Fixture Walker", "{3}{U}", 4).Build());
        Put(CardDefinition.Land("Fixture Quarry").Build());
        var aura = (Permanent)game.Place(owner, "Pacifism");
        aura.AttachTo(bear);
        made.Add(aura);
        foreach (var real in new[] { "Short Sword", "Island", "Swamp", "Forest" }) made.Add((Permanent)game.Place(owner, real));
        return [.. made];
    }

    /// <summary>The board just before the ability resolves: every permanent's state, and those the words name then.</summary>
    private sealed record Moment(Snap Snap, IReadOnlyCollection<Permanent> Named, bool Lifelink, Permanent? Original = null,
        Player? CopyCreator = null, int BoostAmount = 1, Permanent? ReturningFromGraveyard = null)
    {
        public Dictionary<Permanent, State> States => Snap.States;
    }

    private static Moment Look(TestGame game, TriggeredWords words, Card source, Player you, Permanent[]? targets,
        IReadOnlyCollection<Permanent> attackers, Board board, Permanent? entrant = null)
    {
        var snap = Capture(game, words);
        // CR 702.15b, 113.7a: the source's lifelink, as it is or last was.
        var permanentSource = source as Permanent;
        var lifelink = permanentSource is not null && CombatAbilities.HasKeyword(permanentSource, "Lifelink");
        // A choice is made as the ability resolves: Compare reads what was picked.
        // A counter printed beside a token is on the source all the same.
        if ((words.Token is not null || words.Made is not null) && words.Counter is null && !words.Destroys || words.Chooses > 0)
            return new(snap, [], lifelink);
        // What is copied is named as the ability resolves, or as it last was (CR 608.2h).
        if (words.Copies is var (_, ofEntrant))
        {
            var original = targets?[0] ?? (ofEntrant ? entrant : permanentSource);
            return new(snap, [], lifelink, original, words.CopiesForOriginalController ? original?.Controller : you);
        }
        var states = snap.States;
        // CR 603.2: "it" in a trigger on an entry is the permanent that entered; in any other it is the source.
        if (entrant is not null && words.Subject is "it" or "that creature" && targets is null) return new(snap, states.ContainsKey(entrant) ? [entrant] : [], lifelink);
        // A line may change a player and permanents, such as a draw followed by a group pump.
        var stillPresent = permanentSource is not null && states.ContainsKey(permanentSource);
        IReadOnlyCollection<Permanent> named =
            words.ChangesAPlayer && !words.Destroys && words.Power == 0 && words.Toughness == 0
                && words.Counter is null && words.Keywords.Count == 0 && !words.Gives
                && words.Restrictions.Count == 0 && words.Own is not TapHostEffectGame ? []
            : targets is not null ? targets
            : IsSource(words.Subject) ? stillPresent ? [permanentSource!] : []
            : IsHost(words.Subject) ? [permanentSource is not null && Hosts.TryGetValue(permanentSource, out var host) ? host : board.Yours[0]]
            : [.. states.Keys.Where(p => Picks(words.Subject, p, permanentSource, you, attackers))];
        // CR 611.2b: "for as long as you control it" never starts once the source is gone.
        if (words.WhileSource && !stillPresent) return new(snap, [], lifelink);
        // A source that has died is no permanent to change (CR 400.7); every other line names something on this board.
        if (!words.ChangesAPlayer && (stillPresent || !IsSource(words.Subject)))
            named.Should().NotBeEmpty($"'{words.Subject}' names something on this board");
        if (words.Own is CountedAmountEffectGame counted)
            counted.PrepareAmount(game, you, permanentSource, entrant);
        words.Own?.Prepare(game, words, named);
        // CR 400.7e: a self-death trigger can return the card its source became in the graveyard.
        var returning = words.Returns && IsSource(words.Subject)
            && (words.Trigger is "When ~ dies" or "When ~ is put into a graveyard from the battlefield")
            && permanentSource is { Zone: ZoneType.Graveyard, IsToken: false } ? permanentSource : null;
        return new(snap, named, lifelink, BoostAmount: words.Boost?.Count(game, you, permanentSource) ?? 1,
            ReturningFromGraveyard: returning);
    }

    /// <summary>
    /// The source's event happens and its ability resolves; then every permanent is as the printed words say. <paramref
    /// name="source"/> is on the battlefield under <paramref name="you"/>, except for an entry, which
    /// <paramref name="enter"/> makes.
    /// </summary>
    public static async Task Play(TestGame game, Player you, Player foe, TriggeredWords words, Func<Permanent>? enter,
        Permanent? source, bool sourceLeaves = false, Func<Task<Permanent>>? castEntry = null,
        bool entryReplacedWithTapped = false)
    {
        words.Boost?.Arrange(game);
        if (words.Boost is { CountsSourceCounters: true } && PrintedBaseSize.Of(words.Subject) is { } size)
            size.Arrange(game);
        if (words.Own is CounterThenRevealFirstLandEffectGame counterThenReveal)
        {
            await counterThenReveal.Play(game, you, source!, words, sourceLeaves);
            return;
        }
        // CR 400.7, 608.2d: "you may return this creature" offers nothing once it has left.
        if (sourceLeaves && words is { Returns: true, Subject: "~" }) words = words with { NothingToAsk = true };
        if (words is { Counter: var counter, Counters: 1, Subject: "~", ChangesAPlayer: false }
            && counter == CounterType.PlusOnePlusOne)
        {
            if (words.Optional && words.Trigger is "Whenever an opponent casts a spell" or "Whenever a player casts a spell")
            {
                await OptionalCastCountersInAGameTests.Verify(game, you, foe, source!, words, sourceLeaves);
                return;
            }
            if (!words.Optional && words.Trigger == "Whenever a player casts a spell")
            {
                await MandatoryCastCountersInAGameTests.Verify(game, you, source!, words, sourceLeaves);
                return;
            }
        }
        if (words.UpkeepIf is { } upkeep)
        {
            await TriggeredUpkeepIf.Verify(game, you, source!, upkeep.MinimumPower, upkeep.Draws, sourceLeaves);
            return;
        }
        if (words.SelfEntryMinimumPower is { } minimum)
        {
            await SelfEntryPowerDrawInAGameTests.Verify(game, you, enter!, minimum);
            return;
        }
        if (words.UpkeepLandToken is { } landToken)
        {
            await TriggeredUpkeepIf.VerifyLandToken(game, you, foe, source!, landToken.MinimumLands, landToken.Token, sourceLeaves);
            return;
        }
        if (words.CastPower is { } castPower)
        {
            await castPower.Verify(game, you, source!, sourceLeaves, words.Doubler == you);
            return;
        }
        EventCounterGames.ArrangeGroup(game, you, words);
        if ((words.Power != 0 || words.Toughness != 0) && NamedPermanentWitnesses.Name(words.Subject) is { } exact)
            NamedPermanentWitnesses.Put(game, you, exact);
        var board = Board.Of(game, you, foe);
        if (words.Subject.Contains("that entered this turn", StringComparison.Ordinal)
            || words.Subject.Contains("that entered the battlefield this turn", StringComparison.Ordinal))
            ArrangeRecentRecipients(game, board);
        if (words.Pays is { } price) Fund(game, you, price);
        if (words.TapsToPay is { } tap) FundTaps(game, you, tap.Count, tap.Noun);
        if (words.SacrificesToPay is { } sacrifice)
            FundSacrifice(game, you, sacrifice, keepGroupWitnesses: words.Draws > 0 && (words.Power != 0 || words.Toughness != 0));
        if (words.If is not null) TriggeredIfWitness.Arrange(game, you, words, source);
        if (words.Own is ExileGraveyardCardsEffectGame exile)
            exile.ArrangeAgainst(game, you, foe, words);
        else
            words.Own?.Arrange(game, you, words, () => source);
        if (EntryOf(words.Trigger) is { } entry)
        {
            await PlayEntry(game, you, foe, words, entry, enter, source, board, sourceLeaves);
            return;
        }

        if (words.Trigger.Contains("~ enters", StringComparison.Ordinal))
        {
            var aimsAtCombatant = words.Subject.Contains("attacking or blocking", StringComparison.Ordinal);
            if (aimsAtCombatant)
            {
                game.SetTurn(foe, StepStateType.DeclareBlockers);
                using var scope = game.Game.EnterScope();
                var attacker = board.Theirs.First(p => p.IsEffectivelyCreature());
                LiveAttack.Declare(foe, you, attacker);
                LiveAttack.Block(board.Yours.First(p => p.IsEffectivelyCreature()), attacker);
            }

            // The Aura's host is known only after it enters, before its waiting trigger chooses a target.
            var excludesHost = TriggeredWords.ExcludesEnchantedCreature(words.Subject);
            var chosen = excludesHost ? null : Chosen(words, board, null, you);
            if (!excludesHost) Target(game, you, words, chosen, () => source);
            if (words.Optional) game.Script(you).QueueYesNo(true);
            // A card that enters during combat finds the attackers already declared (CR 508.1).
            if (!aimsAtCombatant && words.Subject.Contains("attacking", StringComparison.Ordinal))
            {
                game.SetTurn(you, StepStateType.DeclareAttackers);
                using var scope = game.Game.EnterScope();
                LiveAttack.Declare(you, foe, [.. chosen ?? [.. board.Yours]]);
            }
            source = castEntry is null ? enter!() : await castEntry();
            var firings = 1;
            if (words.EntersUntapped)
            {
                source.IsTapped.Should().Be(entryReplacedWithTapped, "the entry has the expected tap state");
                firings = entryReplacedWithTapped ? 0 : 1;
                game.Services.Triggers.PendingCount.Should().Be(firings, "only an untapped entry triggers");
            }
            Attach(source, words, board);
            if (excludesHost)
            {
                chosen = Chosen(words, board, source, you);
                Target(game, you, words, chosen, () => source);
            }
            if (sourceLeaves) Leave(game, source);
            var before = Look(game, words, source, you, chosen, [], board);
            await game.ResolveAsync();
            Compare(game, you, words, before, Capture(game, words), firings);
            if (excludesHost && !words.WhileSource && chosen is not null
                && (words.Power != 0 || words.Toughness != 0 || words.Keywords.Count > 0 || words.Gives))
            {
                // CR 514.2: the boost and keyword grant must both end in cleanup.
                game.Services.Effects.ExpireEndOfTurn();
                foreach (var target in chosen.Where(p => p.IsPresentOnBattlefield))
                {
                    var restored = Read(game, target, words);
                    var original = before.States[target];
                    (restored.Power, restored.Toughness, restored.Keywords, restored.Given).Should()
                        .Be((original.Power, original.Toughness, original.Keywords, original.Given));
                }
            }
            // A source that has left is there to attack no more.
            if (sourceLeaves) return;
        }
        else
        {
            Attach(source!, words, board);
        }

        var bearer = source!;
        switch (words.Trigger)
        {
            case "When ~ enters" or "When ~ enters untapped":
                return;
            // CR 603.2: the entry was played above; the same ability triggers again for the other event.
            case var joined when joined.StartsWith(EntersAndWhenever + "you cast ", StringComparison.Ordinal):
                var second = words with { Trigger = "Whenever " + joined[EntersAndWhenever.Length..] };
                await Cast(game, you, you, second, bearer, board, sourceLeaves);
                return;
            case var joined when joined.StartsWith(EntersAndWhenever, StringComparison.Ordinal):
                await DrawsAfterEntry(game, you, foe, words, bearer, board, sourceLeaves);
                return;
            case AttachedAttackEventGame.Equipped or AttachedAttackEventGame.Enchanted:
                var host = board.Yours[0];
                bearer.AttachTo(host);
                await Attack(game, you, foe, words, bearer, board, StepStateType.DeclareAttackers, sourceLeaves, host);
                return;
            // CR 601.2c, 603.2: another player's spell aimed at the source.
            case BecomesTargeted:
                var aimed = SelfBecomesTargetEventGame.Hold(game, foe, targetSpec: TargetSpec.Permanent());
                await Happens(game, you, words, bearer, board, () =>
                {
                    game.Script(foe).QueueNextTargets([bearer]);
                    game.ActAsync(foe, new PriorityAction.CastSpell(aimed, [])).GetAwaiter().GetResult().Should().BeTrue();
                }, sourceLeaves);
                return;
            case var tapHead when tapHead.EndsWith(" becomes tapped", StringComparison.Ordinal):
                await PlayBecomesTapped(game, you, foe, words, bearer, board, sourceLeaves);
                return;
            case "Whenever ~ enters or attacks" or "Whenever ~ attacks" or "Whenever ~ attacks for the first time each turn":
                await Attack(game, you, foe, words, bearer, board, StepStateType.DeclareAttackers, sourceLeaves);
                return;
            case WatchedEntersOrAttacksEventGame.Head:
                // The comparison board already contains Isamaru (CR 704.5j).
                var commander = WatchedEntersOrAttacksEventGame.Designated(game, you, ZoneType.Hand, "Rograkh, Son of Rohgahh");
                await Happens(game, you, words, bearer, board,
                    () => game.Services.Zones.MoveCard(commander, ZoneType.Hand, ZoneType.Battlefield, you), sourceLeaves);
                if (!sourceLeaves)
                    await Attack(game, you, foe, words, bearer, board, StepStateType.DeclareAttackers, false, commander);
                return;
            case var attached when IsAttachedDamage(attached):
                await Attack(game, you, foe, words, bearer, board, StepStateType.CombatDamage, sourceLeaves,
                    bearer.AttachedTo ?? throw new InvalidOperationException("The combat damage fixture needs an attached creature."));
                return;
            case BlocksCreature or HitsCreature:
                await MeetCreatureInCombat(game, you, foe, words, bearer, board, sourceLeaves);
                return;
            case "Whenever ~ deals combat damage to a player" or "Whenever ~ deals combat damage to an opponent":
                await Attack(game, you, foe, words, bearer, board, StepStateType.CombatDamage, sourceLeaves);
                return;
            case "When ~ dies" or "When ~ is put into a graveyard from the battlefield":
            // CR 603.2: the entry was played above; the same ability triggers again as the source dies.
            case "When ~ enters or dies" or "When ~ enters or is put into a graveyard from the battlefield":
                await Happens(game, you, words, bearer, board, () => DiesDrawProof.Kill(game, bearer), sourceLeaves);
                return;
            case var expend when ExpendWords().Match(expend) is { Success: true } threshold:
                await Expend(game, you, foe, words, bearer, board, int.Parse(threshold.Groups[1].Value,
                    System.Globalization.CultureInfo.InvariantCulture), sourceLeaves);
                return;
            case "Whenever a player cycles a card":
                await Cycled(game, you, foe, words, bearer, board, sourceLeaves);
                return;
            case "Whenever you cycle a card" or "Whenever you cycle another card":
                // CR 109.5: "you cycle" does not see another player's cycling.
                await CyclesUnseen(game, foe);
                await Cycled(game, you, you, words, bearer, board, sourceLeaves);
                return;
            case LifeGainEventGame.Head:
            case LifeGainEventGame.OpponentHead:
                await Happens(game, you, words, bearer, board, () => LifeGainEventGame.Gain(game,
                    words.Trigger == LifeGainEventGame.Head ? you : foe, LifeGainEventGame.GainSize), sourceLeaves);
                return;
            case PlayerDiscardsEventGame.YouDiscard or PlayerDiscardsEventGame.OpponentDiscards or PlayerDiscardsEventGame.AnyoneDiscards:
                await Happens(game, you, words, bearer, board, () => PlayerDiscardsEventGame.Discard(game,
                    words.Trigger == PlayerDiscardsEventGame.YouDiscard ? you : foe, PlayerDiscardsEventGame.BatchSize), sourceLeaves);
                return;
            case GraveyardDepartureEventGame.Head:
                await Happens(game, you, words, bearer, board, () => LeaveGraveyard(game, you), sourceLeaves);
                return;
            case ActionCompletedEventGame.Surveil or ActionCompletedEventGame.ScryOrSurveil
                or ActionCompletedEventGame.Explore or ActionCompletedEventGame.Connive:
                await Happens(game, you, words, bearer, board, () => ActionCompletedEventGame.Publish(game, you, words.Trigger), sourceLeaves);
                return;
            case var sacrificeHead when sacrificeHead.StartsWith(SacrificeHead, StringComparison.Ordinal):
                await PlaySacrifice(game, you, words, bearer, board, sourceLeaves);
                return;
            case var drawn when DrawHeads().Match(drawn) is { Success: true } head:
                await Draw(game, head.Groups["who"].Value == "you draw" ? you : foe, you, words, bearer, board, sourceLeaves,
                    head.Groups["nth"].Value switch { "second" => 2, "third" => 3, "fourth" => 4, "fifth" => 5, _ => 1 });
                return;
            case var cast when cast.StartsWith("Whenever you cast ", StringComparison.Ordinal)
                || cast.StartsWith("Whenever an opponent casts ", StringComparison.Ordinal)
                || cast.StartsWith("Whenever a player casts ", StringComparison.Ordinal):
                await Cast(game, you, cast.StartsWith("Whenever you cast ", StringComparison.Ordinal) ? you : foe,
                    words, bearer, board, sourceLeaves);
                return;
            case var hit when hit == WatchedCombatDamageEventGame.HitsYou || Hits().IsMatch(hit):
                await Hit(game, you, foe, words, bearer, board, sourceLeaves);
                return;
            case OpponentAttackThresholdInAGameTests.Head:
                await OpposingDeclaration(game, you, foe, words, bearer, board, sourceLeaves);
                return;
            case var declared when Declarations().IsMatch(declared):
                await Declare(game, you, foe, words, bearer, board, sourceLeaves);
                return;
            default:
                var step = words.Trigger switch
                {
                    "At the beginning of your upkeep" or EachStepEventGame.Upkeep or EachStepEventGame.EachPlayersUpkeep => StepStateType.Upkeep,
                    "At the beginning of your draw step" or EachPlayerStepEventGame.Draw => StepStateType.Draw,
                    ExileGraveyardCardBranchInstructionGame.Head => StepStateType.PreCombatMain,
                    "At the beginning of your end step" or EachPlayerStepEventGame.End => StepStateType.End,
                    "At the beginning of combat on your turn" or EachStepEventGame.Combat => StepStateType.BeginningOfCombat,
                    _ => throw new NotSupportedException($"The games cannot fire '{words.Trigger}'."),
                };
                await Step(game, you, words, bearer, board, step, sourceLeaves);
                return;
        }
    }

    private const string EntersAndWhenever = "When ~ enters and whenever ";

    // CR 603.2c: a creature card of the controller's leaves their graveyard.
    private static void LeaveGraveyard(TestGame game, Player you)
    {
        var card = game.Place(you, "Memnite", ZoneType.Graveyard);
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);
    }

    [GeneratedRegex(@"^Whenever you expend (\d+)$")]
    private static partial Regex ExpendWords();

    [GeneratedRegex(@"^Whenever (?<who>you draw|an opponent draws|a player draws) (?:a card(?<except> except the first one they draw in each of their draw steps)?|(?:your|their) (?<nth>\w+) card each turn)$")]
    private static partial Regex DrawHeads();

    // CR 121.1, 121.2: the drawer draws up to the card the words count, and no further.
    private static async Task Draw(TestGame game, Player drawer, Player you, TriggeredWords words, Permanent source, Board board,
        bool sourceLeaves, int nth)
    {
        if (words.Trigger.Contains("except the first one they draw", StringComparison.Ordinal))
        {
            // The first card of the drawer's own draw step is not the event (CR 504.1).
            game.Place(drawer, "Forest", ZoneType.Library);
            game.SetTurn(drawer, StepStateType.Draw);
            using (game.Game.EnterScope()) Majik.Core.Primitives.Fx.DrawCardsForTests(drawer, 1).Count.Should().Be(1);
            game.Services.Triggers.PendingCount.Should().Be(0, "the draw step's first card is left out");
        }
        game.SetTurn(you);
        for (var i = 0; i < nth; i++) game.Place(drawer, "Forest", ZoneType.Library);
        await Happens(game, you, words, source, board, () =>
        {
            using var scope = game.Game.EnterScope();
            Majik.Core.Primitives.Fx.DrawCardsForTests(drawer, nth).Count.Should().Be(nth, "the cards are drawn");
        }, sourceLeaves);
    }

    private static async Task CyclesUnseen(TestGame game, Player other)
    {
        var card = game.Place(other, "Barren Moor", ZoneType.Hand);
        game.Place(other, "Forest", ZoneType.Library);
        KeywordLines.Give(game, other, "B");
        game.SetTurn(other);
        (await game.ActivateAsync(other, SelfCyclingInAGameTests.Cycling(card))).Should().BeTrue("the card is cycled");
        game.Services.Triggers.PendingCount.Should().Be(0, "only your cycling is named");
        await game.ResolveAsync();
    }

    // CR 702.29c, 603.2: the named player cycles a card; the ability resolves above the cycling one.
    private static async Task Cycled(TestGame game, Player you, Player cycler, TriggeredWords words, Permanent source,
        Board board, bool sourceLeaves)
    {
        var card = game.Place(cycler, "Barren Moor", ZoneType.Hand);
        game.Place(cycler, "Forest", ZoneType.Library);
        KeywordLines.Give(game, cycler, "B");
        var targets = Chosen(words, board, source, you);
        Target(game, you, words, targets, () => source);
        if (words.Optional) game.Script(you).QueueYesNo(true);
        game.SetTurn(you);
        (await game.ActivateAsync(cycler, SelfCyclingInAGameTests.Cycling(card))).Should().BeTrue("the card is cycled");
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        if (sourceLeaves) Leave(game, source);
        var before = Look(game, words, source, you, targets, [], board);
        await SelfCyclingInAGameTests.ResolveNext(game, you);
        Compare(game, you, words, before, Capture(game, words));
        await game.ResolveAsync();
    }

    // CR 603.2, 603.6a: the entry was played above; now the other event of the same ability, with the draws before it that
    // are not the ones it names.
    private static async Task DrawsAfterEntry(TestGame game, Player you, Player foe, TriggeredWords words, Permanent source,
        Board board, bool sourceLeaves)
    {
        var yours = words.Trigger.Contains("you draw", StringComparison.Ordinal);
        var drawer = yours ? you : foe;
        for (var i = 0; i < 5; i++) game.Place(drawer, "Forest", ZoneType.Library);
        void Draws(int count)
        {
            using var scope = game.Game.EnterScope();
            Majik.Core.Primitives.Fx.DrawCardsForTests(drawer, count).Count.Should().Be(count, "the cards are drawn");
        }

        // The first card of the drawer's own draw step, or their first two cards, are not the event.
        game.SetTurn(drawer, yours ? StepStateType.PreCombatMain : StepStateType.Draw);
        Draws(yours ? 2 : 1);
        var none = Look(game, words, source, you, null, [], board);
        await game.ResolveAsync();
        Compare(game, you, words, none, Capture(game, words), firings: 0);
        game.SetTurn(drawer, StepStateType.PreCombatMain);
        await Happens(game, you, words, source, board, () => Draws(1), sourceLeaves);
    }

    private static async Task Cast(TestGame game, Player you, Player caster, TriggeredWords words, Permanent source, Board board, bool sourceLeaves)
    {
        // CR 601.2i: one spell of the kind the words name, from the fixtures of the product's cast games.
        // CR 707.10: a card's line is played by its cast; the product's games play the copy of "cast or copy".
        const StepStateType step = StepStateType.PreCombatMain;
        game.SetTurn(caster, step);
        int CastFiringsSince(int mark) => game.Services.Triggers.QueuedSince(mark).Count(firing =>
            ReferenceEquals(firing.Source, source)
            && firing is TriggeredAbility { Program: TriggerProgram.FrameProgram { Frame.When: TriggerDef.SpellCast } });

        // A mutant that drops the paid-kicker restriction fires during the plain cast.
        var requiresKicked = words.Trigger == KickedCastRewardInAGameTests.Head || words.If == TriggeredIfWitness.CastWasKicked;
        if (requiresKicked)
        {
            var miss = CastSpells.Of(KickedCastRewardInAGameTests.Head).Miss!;
            var mark = game.Services.Triggers.PendingCount;
            await CastSpells.Cast(game, caster, CastSpells.Hold(game, caster, miss), kicked: miss.Kicked);
            CastFiringsSince(mark).Should().Be(0, "the same spell cast without kicker does not trigger");
            await game.ResolveAsync();
        }

        var targets = Chosen(words, board, source, you);
        Target(game, you, words, targets, () => source);
        // An ordinal mutant can ask for its target during the earlier casts.
        var ordinal = OrdinalCastGame.IsOrdinal(words.Trigger);
        CastSpells.Spell match;
        if (ordinal)
        {
            var (nth, counted, miss) = OrdinalCastGame.Fixtures(words.Trigger);
            var earlier = game.Services.Triggers.PendingCount;
            await OrdinalCastGame.LeadUp(game, caster, nth, counted, miss);
            CastFiringsSince(earlier).Should().Be(0, "only the indicated matching cast triggers");
            await game.ResolveAsync();
            match = counted;
        }
        else
        {
            var head = requiresKicked ? KickedCastRewardInAGameTests.Head
                : words.Trigger.Replace("cast or copy ", "cast ", StringComparison.Ordinal);
            match = CastSpells.Of(head).Match!;
        }

        if (NoManaSpentConditionGame.IsWording(words.If)) match = match with { Cost = "{0}", Pool = null };
        // CR 603.2: the number of counters is the one the source has as the spell is cast.
        if (words.Trigger.EndsWith("counters on ~", StringComparison.Ordinal))
            source.Counters.Add(CounterType.Charge, CastSpells.CountersForManaValue);
        var card = CastSpells.Hold(game, caster, match);
        var countered = game.Record<Majik.Core.Domain.DomainEvents.SpellCounteredEvent>();
        if (words.Optional) game.Script(you).QueueYesNo(true);
        var libraryTop = words.Own is ThatPlayerDrawEffectGame
            ? caster.Zones.Library.GetCards().Take(ThatPlayerDrawEffectGame.Cards(words.OwnWords!)).ToArray()
            : you.Zones.Library.GetCards().Take(words.Draws + (words.Own?.DrawsFor(words) ?? 0)).ToArray();
        var draws = game.Record<CardDrawnEvent>();
        var pending = game.Services.Triggers.PendingCount;
        var aimedAt = CastAtTargetGame.IsTargetingHead(words.Trigger)
            ? CastAtTargetGame.Target(game, you, source, words.Trigger) : null;
        await CastSpells.Cast(game, caster, card, aimedAt, match.Kicked);
        if (ordinal || aimedAt is not null || match.Kicked is true)
            CastFiringsSince(pending).Should().Be(1, "this is the matching cast");
        if (aimedAt is not null && words.CopiedCasts is not null) game.Script(you).QueueTargets([]);
        if (words.DamageCountsSourceCounters)
        {
            // CR 608.2c, 608.2h: the new counters count only if the source stays on the battlefield.
            using (game.Game.EnterScope()) source.Counters.Add(CounterType.PlusOnePlusOne, 2);
            var doubled = words.Doubler is not null && source.Controller == words.Doubler ? 2 : 1;
            var existing = source.Counters.Count(CounterType.PlusOnePlusOne);
            words = words with { Damage = existing + (sourceLeaves ? 0 : words.Counters * doubled) };
        }
        if (words.DealsSourcePower)
        {
            var doubled = words.Doubler is not null && source.Controller == words.Doubler ? 2 : 1;
            var power = source.GetEffectivePower() + (sourceLeaves ? 0 : words.Counters * doubled);
            words = words with { Dealt = (Math.Max(0, power), words.Dealt!.Value.To) };
        }
        if (sourceLeaves) Leave(game, source);

        Moment? before = null;
        Snap? after = null;
        void Watch() => game.Script(caster).QueuePriorityAt(step, _ =>
        {
            // CR 603.3b, 702.108. Prowess on the source or its neighbours can resolve first.
            if (game.Services.Stack.GetAll().LastOrDefault() is TriggeredAbility { KeywordName: Majik.Core.Keywords.ProwessFactory.Keyword })
            {
                Watch();
                return PriorityAction.Pass;
            }
            card.Zone.Should().Be(ZoneType.Stack);
            draws.Should().BeEmpty("the draw waits for the triggered ability to resolve");
            before = Look(game, words, source, you, targets, [], board);
            game.Script(caster).QueuePriorityAt(step, _ =>
            {
                // An instant reaches the graveyard either way, so the counter itself is asked for.
                if (words.Own is CounterCastEffectGame)
                    countered.Should().ContainSingle("the spell that caused it is countered (CR 701.6a)")
                        .Which.CounteredSpell.Card.Should().BeSameAs(card);
                else
                    card.Zone.Should().Be(ZoneType.Stack, "the trigger resolves over the spell that caused it");
                after = Capture(game, words);
                return PriorityAction.Pass;
            });
            return PriorityAction.Pass;
        });
        Watch();
        await game.ResolveAsync();
        before.Should().NotBeNull();
        after.Should().NotBeNull();
        var cannotPay = sourceLeaves && words.SacrificesToPay is { } price && SacrificePriceFixture.IsSelf(price);
        Compare(game, you, words, before!, after!, cannotPay ? 0 : 1);
        draws.Select(draw => draw.Card).Should().Equal(cannotPay ? [] : libraryTop);
        if (ordinal)
        {
            pending = game.Services.Triggers.PendingCount;
            await CastSpells.Cast(game, caster, CastSpells.Hold(game, caster, match));
            CastFiringsSince(pending).Should().Be(0, "the next matching cast is past the ordinal");
            await game.ResolveAsync();
        }
    }

    // CR 700.14: you expend N as you spend your Nth total mana to cast spells during a turn. One mana is spent for each spell
    // (a Lightning Bolt at the other player, which no permanent of the board is part of), and nothing triggers until the
    // Nth; then the ability is looked at around its resolution, as an event's is.
    private static async Task Expend(TestGame game, Player you, Player foe, TriggeredWords words, Permanent source,
        Board board, int threshold, bool sourceLeaves)
    {
        const StepStateType step = StepStateType.PreCombatMain;
        game.SetTurn(you, step);
        var targets = Chosen(words, board, source, you);
        for (var spent = 1; spent <= threshold; spent++)
        {
            var bolt = game.Place(you, "Lightning Bolt", ZoneType.Hand);
            game.AddMana(you, "R");
            (await game.CastAsync(you, bolt, foe)).Should().BeTrue("a Lightning Bolt is cast for each mana");
            var triggered = game.Services.Triggers.PendingCount + game.Services.Stack.GetAll().Count(o => o is not Majik.Core.Spells.Spell);
            if (spent < threshold)
                triggered.Should().Be(0, $"{spent} mana of the {threshold} is not yet expending {threshold}");
        }
        Target(game, you, words, targets, () => source);
        if (sourceLeaves) Leave(game, source);

        // The Bolts are still on the stack. Compare the seats around the Expend
        // trigger itself, before any of those spells changes their life totals.
        Moment? before = null;
        Snap? after = null;
        game.Script(you).QueuePriorityAt(step, _ =>
        {
            before = Look(game, words, source, you, targets, [], board);
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(step, _ =>
        {
            after = Capture(game, words);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        before.Should().NotBeNull("priority comes with the Expend ability on the stack");
        after.Should().NotBeNull("priority comes back after the Expend ability resolves");
        Compare(game, you, words, before!, after!);
    }

    // The step begins and the ability is looked at around its resolution, as an attack's is.
    private static async Task Step(TestGame game, Player you, TriggeredWords words, Permanent source, Board board,
        StepStateType step, bool sourceLeaves)
    {
        var active = words.Trigger is EachStepEventGame.Upkeep or EachStepEventGame.EachPlayersUpkeep or EachStepEventGame.Combat
            or EachPlayerStepEventGame.Draw or EachPlayerStepEventGame.End
            ? game.Players.Last(player => player != you) : you;
        game.SetTurn(active);
        var targets = Chosen(words, board, source, you);
        Target(game, you, words, targets, () => source);
        if (words.Optional) game.Script(you).QueueYesNo(true);
        Moment? before = null;
        Snap? after = null;
        void Watch() => game.Script(active).QueuePriorityAt(step, _ =>
        {
            // CR 726.2: the monarch draws at this end step too. The line's ability is looked at once that has resolved.
            if (game.Services.Stack.GetAll().LastOrDefault() is TriggeredAbility { Source: "The monarch" })
            {
                Watch();
                return PriorityAction.Pass;
            }

            if (sourceLeaves) Leave(game, source);
            before = Look(game, words, source, you, targets, [], board);
            game.Script(active).QueuePriorityAt(step, _ =>
            {
                after = Capture(game, words);
                return PriorityAction.Pass;
            });
            return PriorityAction.Pass;
        });
        Watch();
        await game.BeginStepAsync(step);
        before.Should().NotBeNull($"priority comes in {step} with the ability on the stack");
        after.Should().NotBeNull($"priority comes back in {step} once the ability has resolved");
        // CR 603.4: an intervening condition that requires the source on the battlefield fails after it leaves.
        var firings = sourceLeaves && TriggeredIfWitness.NeedsSourceOnBattlefield(words.If) ? 0 : 1;
        Compare(game, you, words, before!, after!, firings);
    }

    // CR 113.7a, 400.7: the source is exiled from wherever it is once the ability has triggered.
    private static void Leave(TestGame game, Permanent source)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(source, source.Zone, ZoneType.Exile);
    }

    // The event, then the board as the ability is about to resolve, then the board once it has.
    private static async Task Happens(TestGame game, Player you, TriggeredWords words, Permanent source, Board board,
        Action happen, bool sourceLeaves)
    {
        var targets = Chosen(words, board, source, you);
        Target(game, you, words, targets, () => source);
        if (words.Optional) game.Script(you).QueueYesNo(true);
        happen();
        if (sourceLeaves) Leave(game, source);
        var before = Look(game, words, source, you, targets, [], board);
        await game.ResolveAsync();
        Compare(game, you, words, before, Capture(game, words));
    }

    /// <summary>Whether the words name the damage the attached creature deals, combat or any (CR 120.3, 510.2).</summary>
    internal static bool IsAttachedDamage(string trigger) =>
        trigger is AttachedCombatDamageEventGame.Equipped or AttachedCombatDamageEventGame.Enchanted
            or AttachedDamageEventGame.Equipped or AttachedDamageEventGame.Enchanted
            or AttachedDamageEventGame.AnOpponent or AttachedDamageEventGame.CombatToAnOpponent
            or EnchantedCombatToAnOpponent;

    private const string EnchantedCombatToAnOpponent = "Whenever enchanted creature deals combat damage to an opponent";

    private static readonly ConditionalWeakTable<Permanent, Permanent> Hosts = [];

    // CR 303.4, 301.5: what an Aura or an Equipment names as its host is what it is attached to.
    private static void Attach(Permanent source, TriggeredWords words, Board board)
    {
        var aura = source.GetEffectiveSubtypes().Contains(CardSubtype.Aura);
        if (!IsHost(words.Subject) && !aura
            && !IsAttachedDamage(words.Trigger) && !TriggeredWords.ExcludesEnchantedCreature(words.Subject)) return;
        // CR 303.4c: use a legal host when the Aura asks for a land or a creature with specific characteristics.
        var host = aura && (words.Own is TapHostEffectGame || AuraEnchant.Printed(source)?.Description == "target land")
            ? board.Yours.First(p => AuraEnchant.CanEnchant(source, p))
            : board.Yours[0];
        source.AttachTo(host);
        Hosts.AddOrUpdate(source, host);
    }

    // The attack is the turn's own declaration (CR 508.1), and the ability is looked at around its resolution, in the step
    // it resolves in, before anything else of the turn.
    private static async Task Attack(TestGame game, Player you, Player foe, TriggeredWords words, Permanent source,
        Board board, StepStateType step, bool sourceLeaves, Permanent? host = null)
    {
        var attacker = host ?? source;
        var countsSourceCounters = words.Boost is { CountsSourceCounters: true };
        if (countsSourceCounters)
        {
            source.Counters.Add(CounterType.PlusOnePlusOne, 2);
            source.Counters.Add(CounterType.Charge, 1);
        }
        var lateAttacker = words.GainsPerAttacker ? game.Place(you, "Memnite") as Permanent : null;
        // A land, a Vehicle or an artifact attacks only once something has made it a creature (CR 508.1a).
        if (!attacker.IsEffectivelyCreature())
            using (game.Game.EnterScope())
                TypeEffects.RegisterLandAnimation(game.Services.Effects, attacker, null, 2, 4, grantsHaste: true);
        attacker.ClearSummoningSickness();
        var targets = Chosen(words, board, source, you, foe);
        var attackers = new List<Permanent> { attacker };
        if (words.Subject.Contains("attacking", StringComparison.Ordinal))
        {
            var others = (targets ?? board.Yours.ToArray()).Where(p => p.HasType(CardType.Creature));
            // Leave priority after combat damage so the counter observer can see the ability resolve (CR 117.3b, 510.3).
            attackers.AddRange(step == StepStateType.CombatDamage && words.Counter is not null ? others.Take(2) : others);
        }
        game.SetTurn(you);
        if (words.Trigger is "Whenever ~ deals combat damage to a player" or "Whenever ~ deals combat damage to an opponent")
            SelfCombatDamageEventGame.NoncombatDoesNotTrigger(game, source, foe);
        if (words.Trigger is AttachedCombatDamageEventGame.Equipped or AttachedCombatDamageEventGame.Enchanted
            or EnchantedCombatToAnOpponent)
        {
            // CR 120.3, 510.2: damage that is not combat damage is not the event.
            using (game.Game.EnterScope()) Majik.Core.Primitives.Fx.DealDamageFrom(attacker, foe, 1);
            await DefendingPlayerDamageInAGameTests.Announce(game, you);
            game.Services.Stack.GetAll().Should().BeEmpty($"noncombat damage is not '{words.Trigger}'");
        }
        DecisionLog? payments = null;
        if (!sourceLeaves && words.TapsToPay is { } tap && TapNouns.Names(tap.Noun, source))
        {
            // CR 702.20b: an already-tapped attacker would also be absent when the reading loses "other".
            using (game.Game.EnterScope()) EffectDef.GrantKeywords.GrantTo(source, "Vigilance");
            payments = new DecisionLog();
            payments.Attach(game.Game);
        }
        Target(game, you, words, targets, () => source, foe);
        if (step == StepStateType.CombatDamage) OtherLines.DeclineMyriad(game, you, foe, attackers);
        if (words.Optional) game.Script(you).QueueYesNo(true);
        var attack = new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, foe))]);
        game.Script(you).QueueAttackers(_ =>
        {
            // The turn-based draw has happened. Set the hand count before declaring the attack (CR 504.1, 508.1).
            if (words.If is { } condition && PlayerCountConditionGame.Expect(condition)
                is { Who: ConditionDef.CountSubject.You, Measure: ConditionDef.CountMeasure.Hand } count)
                PlayerCountConditionGame.PutAtThreshold(game, you, count);
            return attack;
        });
        var attacksAgain = !sourceLeaves
            && words.Trigger == "Whenever ~ attacks for the first time each turn"
            && words.Own is UntapGroupEffectGame
            && words.OwnWords?.Contains("additional combat phase", StringComparison.Ordinal) == true;
        if (attacksAgain) game.Script(you).QueueAttackers(attack);
        Moment? before = null;
        Snap? after = null;
        var expected = words;
        game.Script(you).QueuePriorityAt(step, _ =>
        {
            // CR 608.2h: the count is read at resolution or as the source last was on the battlefield.
            int? lastCount = null;
            if (countsSourceCounters)
            {
                source.Counters.Add(CounterType.PlusOnePlusOne, 1);
                if (sourceLeaves) lastCount = source.Counters.Count(CounterType.PlusOnePlusOne);
            }
            if (sourceLeaves) Leave(game, source);
            if (lateAttacker is not null && game.Game.Combat is { } combat)
            {
                // CR 508.4, 608.2h: the creature joins after declaration and is counted when the trigger resolves.
                lateAttacker.Tap();
                combat.PutAttacking(lateAttacker, AttackTarget.Player(foe));
                expected = words with { Gains = words.Gains * combat.Attacks.Count };
            }
            before = Look(game, words, source, you, targets, attackers, board);
            if (lastCount is { } amount) before = before with { BoostAmount = amount };
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(step, _ =>
        {
            after = Capture(game, words);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        before.Should().NotBeNull($"the turn reaches {step}");
        after.Should().NotBeNull($"priority comes back in {step} once the ability has resolved");
        var cannotPay = sourceLeaves && words.SacrificesToPay is { } sacrifice && SacrificePriceFixture.IsSelf(sacrifice);
        if (cannotPay) game.Script(you).YesNoAsked.Should().BeEmpty("the departed source cannot pay (CR 118.3, 400.7)");
        Compare(game, you, expected, before!, after!, cannotPay ? 0 : 1);
        if (attacksAgain)
            game.Services.TurnState.CombatPhasesThisTurn.Should().Be(2, "the second attack does not add a combat (CR 508.3a)");

        if (payments is not null && words.TapsToPay is { } price)
        {
            before!.Snap.Tapped!.Should().NotContain(source, "the attacking source has vigilance");
            var choice = payments.Entries.Select(entry => entry.Decision).OfType<DeclarativeChoice>()
                .Single(decision => decision.Request.Tap is not null);
            choice.Request.Candidates!.Contains(source).Should().Be(!price.ExcludesSource,
                "an untapped source matching the noun is offered according to whether the price says another or other");
        }
    }

    // CR 121.1, 119.3: the controller of the ability draws and gains what the words say, and no other seat is touched.
    private static void CompareSeats(TestGame game, Player you, TriggeredWords words, Snapshot was, Snapshot now, int firings,
        object? struck, int linked, IReadOnlyList<Player> returnedTo)
    {
        var seats = game.Players.ToList();
        for (var i = 0; i < seats.Count; i++)
        {
            var yours = ReferenceEquals(seats[i], you);
            var label = $"{seats[i].Name}{(yours ? " (you)" : "")}, after '{words.Trigger}'";
            // Every line draws before it discards, or holds a card to discard already (CR 609.3).
            var hand = was[i].Hand.Count;
            for (var time = 0; yours && time < firings; time++)
                hand = words.DiscardsFirst ? Math.Max(0, hand - words.Discards) + words.Draws
                    : Math.Max(0, hand + words.Draws - words.Discards);
            now[i].Hand.Count.Should().Be(hand
                + returnedTo.Count(owner => ReferenceEquals(owner, seats[i])), $"{label}: cards in hand");
            var taken = words.Draws + words.Mills + words.Looks.Where(look => look.StartsWith("surveil", StringComparison.Ordinal))
                .Sum(look => int.Parse(look.AsSpan(look.IndexOf(' ') + 1), System.Globalization.CultureInfo.InvariantCulture));
            now[i].Library.Should().Be(was[i].Library - (yours ? taken * firings : 0), $"{label}: cards in library");
            var change = yours ? words.Gains - words.YouLose : -(words.Loses + words.Damage);
            var dealt = ReferenceEquals(seats[i], struck) ? words.Dealt!.Value.Amount * firings : 0;
            now[i].Life.Should().Be(was[i].Life + change * firings - dealt + (yours ? linked : 0), $"{label}: life");
        }
    }

    private static readonly SelfCountBonusFamily SelfCountBonus = new();

    private static (int Power, int Toughness) LandBonusPerLand(string name)
    {
        if (EmbeddedCardRepository.Shared.GetByName(name) is not { } row) return default;
        var power = 0;
        var toughness = 0;
        foreach (var line in PrintedLines.Of(row))
        {
            if (SelfCountBonus.Read(row, line)?.Parameters is not { } parameters) continue;
            var perLand = Regex.Match(parameters, @"^([+-][0-9])/([+-][0-9]) land you control$", RegexOptions.CultureInvariant);
            if (!perLand.Success) continue;
            power += StaticBonusFamily.Number(perLand.Groups[1].Value);
            toughness += StaticBonusFamily.Number(perLand.Groups[2].Value);
        }
        return (power, toughness);
    }

    private static void Compare(TestGame game, Player you, TriggeredWords words, Moment moment, Snap snap, int firings = 1)
    {
        var after = snap.States;
        var counterGrants = words.Counter is { } kind ? CounterGrants(game, after.Keys, kind) : null;
        if (words.TapsToPay is { } tap)
        {
            var paid = snap.Tapped!.Except(moment.Snap.Tapped!).Where(moment.States.ContainsKey).ToArray();
            paid.Should().HaveCount(tap.Count * firings, "the trigger taps exactly its printed cost");
            paid.Should().OnlyContain(p => ReferenceEquals(p.Controller, you) && TapNouns.Names(tap.Noun, p));
        }
        HashSet<ICard>? sacrificed = null;
        if (words.SacrificesToPay is { } sacrifice)
        {
            var paid = SacrificePayments.GetOrCreateValue(game)
                .Skip(moment.Snap.Sacrifices).Take(snap.Sacrifices - moment.Snap.Sacrifices).ToArray();
            SacrificePriceFixture.CheckPaid(game, you, sacrifice, paid, firings);
            sacrificed = paid.Select(payment => payment.SacrificedCard).ToHashSet();
        }
        if (words.Chooses > 0)
        {
            var picked = Picked.GetOrCreateValue(game);
            picked.Should().HaveCount(words.Chooses * firings, $"'{words.Subject}' is chosen as the ability resolves");
            moment = moment with { Named = [.. picked] };
        }
        if (Offers.TryGetValue(game, out var wrong)) wrong.Should().BeEmpty();
        // Exiling cards from a graveyard changes no seat and no permanent: the line's other instructions are judged as usual.
        if (words.Own is ExileGraveyardCardsEffectGame buried)
            buried.Check(game, you, words, moment.Named, moment.Snap.Seats, snap.Seats, firings);
        else if (words.Own is not null) { CompareOwn(game, you, words, moment, snap, firings, sacrificed); return; }
        // CR 118.12: a chosen target is still untouched when the required payment cannot be made.
        if (firings == 0) moment = moment with { Named = [] };
        // CR 603.5: "you may" is asked, and a line without it asks nothing.
        if (words.Destroys || words.Returns || words.Blinks is not null)
            game.Script(you).YesNoAsked.Any().Should().Be(words.Optional && !words.NothingToAsk, "'you may' is asked and only then");
        // CR 603.3d: a targeted recipient is asked for, so a line that never asked has not triggered.
        if (firings > 0 && words.Dealt is { To: var to } && to is not ("you" or "them" or "that player" or "defending player"))
            StruckBy(game, you, words).Should().NotBeNull($"a target is chosen after '{words.Trigger}'");
        var struck = words.Dealt is { Amount: > 0 } ? StruckBy(game, you, words) : null;
        // Damage to a permanent that left before the ability resolved is not dealt.
        if (struck is Permanent gone && !moment.States.ContainsKey(gone)) struck = null;
        var linked = struck is not null && moment.Lifelink ? words.Dealt!.Value.Amount * firings : 0;
        // CR 111.7: a token returned to a hand ceases to exist.
        var returnedTo = words.Returns ? moment.Named.Where(p => !p.IsToken).Select(p => p.Owner!).ToList() : [];
        if (firings > 0 && moment.ReturningFromGraveyard is { Owner: { } owner } card)
        {
            owner.Zones.Hand.GetCards().Should().Contain(card, "the departed source returns to its owner's hand");
            returnedTo.Add(owner);
        }
        CompareSeats(game, you, words, moment.Snap.Seats, snap.Seats, firings, struck, linked, returnedTo);
        Looked(game).Skip(moment.Snap.Looked).Should().Equal(Enumerable.Repeat(words.Looks, firings).SelectMany(looks => looks).Select(look => (you, look)),
            $"scries and surveils after '{words.Trigger}'");
        var seat = game.Players.ToList().IndexOf(you);
        var toAnOpponent = struck is Player hit && !ReferenceEquals(hit, you) ? words.Dealt!.Value.Amount * firings : 0;
        (snap.Damage[seat] - moment.Snap.Damage[seat]).Should().Be(words.Damage * firings * (game.Players.Count() - 1) + toAnOpponent,
            $"damage to each opponent after '{words.Trigger}'");
        foreach (var (name, count, tapped) in new[] { words.Made, words.Investigated }.OfType<(string Name, int Count, bool Tapped)>())
        {
            // A token copy of an Aura source comes and goes on its own (CR 704.5m), so the tokens are picked by name.
            var made = after.Keys.Where(p => p.IsToken && p.Name == name && !moment.States.ContainsKey(p)).ToList();
            made.Should().HaveCount(count * firings * (words.Doubler == you ? 2 : 1), $"tokens after '{words.Trigger}'");
            // CR 614.12: an opponent's Thalia, Heretic Cathar has your creatures enter tapped, tokens among them.
            var slowed = game.Players.Any(seat => seat != you
                && seat.Zones.Battlefield.GetCards().Any(card => card.Name == "Thalia, Heretic Cathar"));
            made.Should().OnlyContain(p => p.Controller == you && p.IsTapped == (tapped || slowed && p.IsEffectivelyCreature()));
        }
        if (words.Copies is var (copies, _))
        {
            var made = after.Keys.Where(p => p.IsToken && !moment.States.ContainsKey(p)).ToList();
            made.Should().HaveCount(copies * firings * (words.Doubler is not null && words.Doubler == moment.CopyCreator ? 2 : 1),
                $"tokens after '{words.Trigger}'");
            made.Should().OnlyContain(p => p.Controller == moment.CopyCreator && p.Name == moment.Original!.Name,
                $"copies after '{words.Trigger}'");
        }
        if (words.Token is { } token)
            token.Compare(you, after.Keys.Where(p => p.IsToken && p.IsEffectivelyCreature() && !moment.States.ContainsKey(p) && p.Name != words.Made?.Name && p.Name != words.Investigated?.Name), token.Count * firings * (words.Doubler == you ? 2 : 1));
        var counterPower = words.Counter == CounterType.PlusOnePlusOne ? words.Counters
            : words.Counter == CounterType.MinusOneMinusOne ? -words.Counters : 0;
        // CR 611.3a: returning a land changes a printed bonus for each land you control.
        var returnedLands = words is { Returns: true, Subject: "land you control" } ? moment.Named.Count : 0;
        foreach (var (permanent, was) in moment.States)
        {
            if (sacrificed?.Contains(permanent) == true)
            {
                after.Should().NotContainKey(permanent, "a permanent that paid the cost has left the battlefield");
                continue;
            }
            if (ReferenceEquals(permanent, struck))
            {
                // CR 120.3, 704.5g, 704.5h: marked on a creature, loyalty off a planeswalker.
                var total = was.Marked + words.Dealt!.Value.Amount * firings;
                if (!after.TryGetValue(permanent, out var hurt))
                    (total >= was.Toughness || permanent.HasType(CardType.Planeswalker)).Should().BeTrue($"{permanent.Name} is gone");
                else if (permanent.HasType(CardType.Planeswalker))
                    permanent.Counters.Count(CounterType.Loyalty).Should().Be(Walkers - words.Dealt.Value.Amount * firings);
                else
                    hurt.Should().Be(was with { Marked = total }, $"{permanent.Name} is dealt the damage");
                continue;
            }
            var named = moment.Named.Contains(permanent);
            var label = $"{permanent.Name} under {permanent.Controller?.Name}, named by '{words.Subject}': {named}";
            if (named && words.Returns)
            {
                after.Should().NotContainKey(permanent, label);
                permanent.Zone.Should().Be(ZoneType.Hand, label);
                continue;
            }
            if (named && words.Destroys)
            {
                after.Should().NotContainKey(permanent, label);
                permanent.Zone.Should().Be(words.Exiles ? ZoneType.Exile : ZoneType.Graveyard, label);
                continue;
            }
            if (named && words.Blinks is var (later, mine))
            {
                if (later)
                {
                    after.Should().NotContainKey(permanent, label);
                    // CR 603.7a: a whole turn may have reached the end step already. Another player's is the next one
                    // otherwise, which no "your end step" ability of the source sees.
                    if (permanent.Zone == ZoneType.Exile)
                    {
                        game.SetTurn(game.Players.First(seat => seat != you));
                        game.BeginStepAsync(StepStateType.End).GetAwaiter().GetResult();
                        game.ResolveAsync().GetAwaiter().GetResult();
                    }
                }
                else after.Should().ContainKey(permanent, label);
                permanent.Zone.Should().Be(ZoneType.Battlefield, label);
                permanent.Ref.Should().NotBe(was.Ref, $"{label}: it returns as a new object (CR 400.7)");
                permanent.Controller.Should().Be(mine ? you : permanent.Owner, label);
                continue;
            }
            if (!named)
            {
                after.Should().ContainKey(permanent, label);
                // CR 604.3. Its own size counts the creatures its controller has, the tokens it made among them.
                // Sturmgeist counts its controller's hand, which the draw it triggers for adds to.
                var grown = permanent.Name == "Sturmgeist" && permanent.Controller == you ? words.Draws * firings
                    : permanent.Name != "Geist-Honored Monk" ? 0 : after.Keys.Count(p =>
                    !moment.States.ContainsKey(p) && p.Controller == permanent.Controller && p.IsEffectivelyCreature());
                // CR 613.4c. Storm-Kiln Artist gets +1/+0 for each artifact you control, the Treasures it makes among them.
                var artifacts = permanent.Name != "Storm-Kiln Artist" ? 0 : after.Keys.Count(p =>
                    !moment.States.ContainsKey(p) && p.Controller == permanent.Controller && CurrentCharacteristics.HasType(p, CardType.Artifact));
                // CR 613.4b. Duplicant's size follows the creature card it exiled: what it is then belongs to the games of
                // its other line, so these neither require nor refuse a change of it.
                var now2 = after[permanent];
                var takesASize = permanent.Name == "Duplicant"
                    && permanent.ExiledBy(permanent.Ref).OfType<Permanent>().Any(card => card.HasType(CardType.Creature));
                var (landPower, landToughness) = returnedLands > 0 && permanent.Controller == you
                    ? LandBonusPerLand(permanent.Name) : default;
                var (tokenPower, tokenToughness) = words.Token is not null || words.Made is not null
                    ? CountedSizeGame.NewTokenBonus(permanent,
                        after.Keys.Where(token => token.IsToken && !moment.States.ContainsKey(token))) : default;
                now2.Should().Be(takesASize
                    ? was with { Power = now2.Power, Toughness = now2.Toughness }
                    : was with { Power = was.Power + grown + artifacts + tokenPower - returnedLands * landPower,
                        Toughness = was.Toughness + grown + tokenToughness - returnedLands * landToughness }, label);
                continue;
            }
            var doubled = words.Doubler is not null && permanent.Controller == words.Doubler ? 2 : 1;
            var counters = words.Counters * doubled * firings;
            // CR 122.1a: a counter on a permanent that is no creature changes no power or toughness.
            var fromCounters = permanent.IsEffectivelyCreature() ? counterPower * doubled * firings : 0;
            var (basePower, baseToughness) = firings > 0 && words.BaseSize is { } size
                ? size : (was.Power, was.Toughness);
            var toughness = baseToughness + words.Toughness * moment.BoostAmount * firings + fromCounters;
            if (!after.TryGetValue(permanent, out var now))
            {
                toughness.Should().BeLessThanOrEqualTo(0, $"{label}: only a toughness of 0 takes it off (CR 704.5f)");
                continue;
            }
            now.Power.Should().Be(basePower + words.Power * moment.BoostAmount * firings + fromCounters, label);
            now.Toughness.Should().Be(toughness, label);
            var had = was.Keywords.Split(',');
            var gained = counterGrants is not null && counters > 0 && permanent.IsEffectivelyCreature()
                && permanent.Controller is { } controller ? counterGrants[controller] : [];
            now.Keywords.Should().Be(string.Join(",", Watched(words)
                .Select((k, i) => words.Keywords.Contains(k, StringComparer.OrdinalIgnoreCase)
                    || gained.Contains(k, StringComparer.OrdinalIgnoreCase) ? "True" : had[i])), label);
            now.Counters.Should().Be(was.Counters + counters, label);
            if (words.Gives) now.Given.Should().Be(was.Given + firings, label);
            if (words.Quote is { } quote && firings > 0) TurnChangeWords.GivenAsQuoted(game.Services.Effects, quote);
            now.IgnoresDefender.Should().Be(was.IgnoresDefender || words.IgnoresDefender, label);
            now.Restrictions.Should().Be(string.Join(",", words.Restrictions.Select(_ => true)), label);
        }
    }
}
