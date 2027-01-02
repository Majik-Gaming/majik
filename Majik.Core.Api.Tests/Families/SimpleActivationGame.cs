using System.Globalization;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The group of "all [other] [colour] [nouns]", read here from the words: card type nouns and at most one colour.
/// </summary>
internal sealed partial record PrintedGroup(bool Exiles, bool Other, bool Black, IReadOnlyList<string> Nouns)
{
    private static readonly string[] Types = ["artifacts", "creatures", "enchantments", "lands"];

    private const string DamagedByIt = " whose controller was dealt combat damage by this creature this turn";

    [GeneratedRegex(@" with mana value (?:(?<n>X|[0-9]+) or less|(?<x>X)|equal to the number of (?<counter>[a-z]+) counters on this [a-z]+)$")]
    private static partial Regex Bounding();

    /// <summary>The mana value the words ask for: "exactly" or "at most" a number, which is the announced X ("X"), the
    /// source's counters of a kind, or printed.</summary>
    internal (bool Exactly, string Number, string? Counter)? Bound { get; init; }

    /// <summary>Only the permanents of players this creature dealt combat damage (CR 120.3, 510.2).</summary>
    internal bool Damaged { get; init; }

    internal bool Nonland { get; init; }

    /// <summary>The X the games announce, and the counters they put on the source.</summary>
    internal const int Value = 2;

    internal bool Admits(int manaValue) => Bound is not { } bound || (bound.Number is { Length: > 0 } n && n != "X"
        ? manaValue <= int.Parse(n, CultureInfo.InvariantCulture) : bound.Exactly ? manaValue == Value : manaValue <= Value);

    internal static PrintedGroup Of(string verb, string words)
    {
        var damaged = words.EndsWith(DamagedByIt, StringComparison.Ordinal);
        if (damaged) words = words[..^DamagedByIt.Length];
        (bool, string, string?)? bound = null;
        if (Bounding().Match(words) is { Success: true } m)
        {
            bound = m.Groups["x"].Success ? (true, "X", null)
                : m.Groups["counter"].Success ? (true, "", m.Groups["counter"].Value)
                : (false, m.Groups["n"].Value, null);
            words = words[..m.Index];
        }
        words = words[(words.IndexOf(' ') + 1)..];
        if (words is "nonland permanent")
            return new PrintedGroup(verb == "Exile", false, false, ["artifacts", "creatures", "enchantments"])
                { Bound = bound, Damaged = damaged, Nonland = true };
        var other = words.StartsWith("other ", StringComparison.Ordinal);
        if (other) words = words["other ".Length..];
        var black = words.StartsWith("black ", StringComparison.Ordinal);
        if (black) words = words["black ".Length..];
        // "Nonland permanents": each card type of a permanent but land.
        var nouns = words == "nonland permanents"
            ? ["artifacts", "creatures", "enchantments"]
            : words.Split([", and ", " and ", ", "], StringSplitOptions.None)
                .Select(noun => Types.Contains(noun) ? noun : noun + "s").ToArray();
        if (nouns.Except(Types).Any()) throw new ArgumentException($"'{words}' is no group these games know.", nameof(words));
        return new PrintedGroup(verb == "Exile", other, black, nouns) { Bound = bound, Damaged = damaged };
    }
}

/// <summary>A cost whose objects the payer chooses or counts: "tap", "sacrifice" (several), "return" or "discard".</summary>
internal sealed record ChosenCost(string Kind, int Count, string Noun, bool Other);

/// <summary>
/// What one printed line "[costs]: Draw a card.", "You gain 1 life.", "Scry 1.", "Surveil 1.", "Mill a card.", "Each
/// player mills a card.", "Destroy all [group].", "Exile all [group].", "Return this creature to its owner's hand." or
/// "Return target creature to its owner's hand." asks, read here from its words and never
/// from the engine's reading of it. A new cost adds its arrangement to <see cref="SimpleActivationGame"/>; a new
/// instruction adds its words and what it changes.
/// </summary>
internal sealed partial record PrintedActivation(
    string Mana, bool TapsSource, bool SacrificesSource, string? Noun, bool Another, int Draws, int Life, bool SorcerySpeed, bool OnceEachTurn,
    int Scry, int Surveil, int Mill, bool EachPlayerMills, bool ReturnsSelf, ReturnedTarget? Returns, bool OnlyYourTurn)
{
    [GeneratedRegex(@"^Return (?<joined>this creature and )?(?<what>.+?)(?: from the battlefield)? to (?:its owner's hand|their owners' hands|their owner's hand|your hand)$")]
    private static partial Regex Returning();

    [GeneratedRegex(@"^(?:Return|Put) (?<what>.+) from your graveyard (?<to>to your hand|to the battlefield(?: tapped)?|on (?:top|the bottom) of your library)$")]
    private static partial Regex FromGraveyard();

    internal (string Words, string To)? Graveyard { get; init; }

    /// <summary>The line's cards are drawn by each player, not by the controller alone.</summary>
    internal bool EachPlayerDraws { get; init; }
    internal int LifePaid { get; init; }
    internal int Blight { get; init; }
    internal bool TimedTopPlay { get; init; }

    [GeneratedRegex(@"^Blight (?<n>[1-9][0-9]*)$")]
    private static partial Regex BlightPayment();

    [GeneratedRegex(@"^Pay (?<n>[1-9][0-9]*) life$")]
    private static partial Regex LifePayment();

    [GeneratedRegex(@"^(?<upToTwo>up to two )?(?<another>another )?target (?<noun>.+?)(?<who> you both own and control| you own| you control| an opponent controls| you don't control)?(?<counter> with a counter on it)?$")]
    private static partial Regex Target();
    [GeneratedRegex(@"^You may put (?:a|an) (?<noun>.+) card(?<size> with total power and toughness 5 or less)? from your hand onto the battlefield(?<tapped> tapped)?$")]
    private static partial Regex PuttingFromHand();

    [GeneratedRegex(@"^(?<verb>Destroy|Exile) (?<group>(all|each) .+)$")]
    private static partial Regex Removing();

    /// <summary>The words of a tap or an untap of targets.</summary>
    internal TapWordsRead? Taps { get; init; }

    /// <summary>The targets of <see cref="Taps"/> are held for their controller's next untap step, not tapped.</summary>
    internal bool Holds { get; init; }

    private const string Held = " doesn't untap during its controller's next untap step";

    /// <summary>A life gain whose amount is counted as the ability resolves (CR 608.2h).</summary>
    internal CountedWords? Counted { get; init; }
    internal const string ReturnForIndestructible =
        "You may return another creature you control to its owner's hand. If you do, this creature gains indestructible until end of turn";

    internal bool ReturnsForIndestructible { get; init; }
    internal bool GainsPaidToughness { get; init; }
    internal bool GainsSourcePower { get; init; }
    internal bool OpponentsLosePaidPower { get; init; }

    /// <summary>The kind of card the line puts from the hand, and whether it enters tapped.</summary>
    internal (string Noun, bool Tapped)? FromHand { get; init; }

    /// <summary>The group the line destroys or exiles.</summary>
    internal PrintedGroup? Removal { get; init; }

    [GeneratedRegex(@"^Scry (?<n>[0-9]+)$")]
    private static partial Regex Scrying();

    [GeneratedRegex(@"^Surveil (?<n>[0-9]+)$")]
    private static partial Regex Surveilling();

    [GeneratedRegex(@"^(?<who>Mill|Each player mills) (?<n>a|two|three|four|five) cards?$")]
    private static partial Regex Milling();

    [GeneratedRegex(@"^(?<who>Draw|Each player draws) (?<n>a|two|three|four|five) cards?$")]
    private static partial Regex Draw();

    [GeneratedRegex(@"^You gain (?<n>[0-9]+) life$")]
    private static partial Regex Gain();

    [GeneratedRegex(@"^Sacrifice (?<article>a|an|another) (?<noun>.+)$")]
    private static partial Regex SacrificeOther();

    [GeneratedRegex(@"^Tap (?<n>an|another|two|three|four|five|seven|ten)(?<other> other)? untapped (?<noun>.+) you control$")]
    private static partial Regex Tapping();

    [GeneratedRegex(@"^Sacrifice (?<n>two|three|four|five)(?<other> other)? (?<noun>.+)$")]
    private static partial Regex SacrificingSeveral();

    [GeneratedRegex(@"^Return (?<n>a|an|two|three|four|five) (?<noun>.+) you control to (its|their) owner's hand$")]
    private static partial Regex ReturningAsCost();

    /// <summary>The cost whose objects are chosen, when the line has one.</summary>
    internal ChosenCost? Chosen { get; init; }

    internal bool CopiesNextCast { get; init; }
    internal ZoneType? CommanderDestination { get; init; }

    /// <summary>"Remove a charge counter from ...", as printed.</summary>
    internal string? Removes { get; init; }
    internal (CounterType Type, int Count)? Places { get; init; }

    private static int Count(string word) => word switch
        { "a" or "an" or "another" => 1, "two" => 2, "three" => 3, "four" => 4, "seven" => 7, "ten" => 10, _ => 5 };

    internal static ChosenCost? ChosenOf(string cost)
    {
        if (cost == "Discard a card") return new ChosenCost("discard", 1, "card", false);
        foreach (var (kind, shape) in new[] { ("tap", Tapping()), ("sacrifice", SacrificingSeveral()), ("return", ReturningAsCost()) })
            if (shape.Match(cost) is { Success: true } m)
                return new ChosenCost(kind, Count(m.Groups["n"].Value), m.Groups["noun"].Value,
                    m.Groups["other"].Success || m.Groups["n"].Value == "another");
        return null;
    }

    /// <summary>The creature tokens the line creates.</summary>
    internal TokenWords? Tokens { get; init; }
    internal CountedWords? TokenCount { get; init; }
    internal int TokensPerMatch { get; init; } = 1;
    internal string? PredefinedBatch { get; init; }

    internal bool PhasesOut { get; init; }

    internal bool PhasesAttachment { get; init; }

    /// <summary>The words of a copy the source becomes.</summary>
    internal CopyWords? Copies { get; init; }

    internal string? GainControl { get; init; }
    internal InstructionGame? SharedInstruction { get; init; }
    internal (AttachedHostObservation Action, bool Equipment)? AttachedOperation { get; init; }
    internal InteractionInstructionGame? Interaction { get; init; }

    internal ExileGraveyardActivation? Exiling { get; init; }
    internal bool Detains { get; init; }
    internal StepStateType? RequiredStep { get; init; }
    internal bool OnlyYourUpkeep { get; init; }

    // A period inside a quoted ability a permanent gains ends no sentence of this line (CR 113.2c).
    private static int EndOfFirstSentence(string effect)
    {
        var (open, close) = (effect.IndexOf('"', StringComparison.Ordinal), effect.LastIndexOf('"'));
        if (close <= open || !effect[..open].Contains(" gain", StringComparison.Ordinal)) return effect.IndexOf('.');
        var end = effect.IndexOf('.', close);
        return end >= 0 ? end : close + 1;
    }

    internal static PrintedActivation Of(string line)
    {
        var colon = line.IndexOf(": ", StringComparison.Ordinal);
        // CR 207.2d: a flavor word before the costs says nothing.
        var printedCosts = line[..colon];
        var dash = printedCosts.IndexOf(" — ", StringComparison.Ordinal);
        if (dash >= 0) printedCosts = printedCosts[(dash + 3)..];
        var (costs, effect) = (printedCosts.Split(", "), line[(colon + 2)..]);
        var endOfInstruction = effect.IndexOf(". Activate ", StringComparison.Ordinal);
        if (endOfInstruction < 0)
            endOfInstruction = effect.IndexOf(". Any player may activate this ability", StringComparison.Ordinal);
        var unrestricted = effect[..(endOfInstruction >= 0 ? endOfInstruction : effect.Length)].TrimEnd('.');
        var returnsForIndestructible = unrestricted == ReturnForIndestructible;
        var control = GainControlInstructionGame.Reads(unrestricted) ? unrestricted : null;
        var instruction = control is not null || TopTakeObserver.Reads(unrestricted) || TopOrderObserver.Reads(unrestricted)
            || LookAssignmentsObserver.Reads(unrestricted) || FixedKeywordWords.Read(unrestricted) is not null
            ? unrestricted : effect[..EndOfFirstSentence(effect)];
        static int Word(string n) => n switch { "a" => 1, "two" => 2, "three" => 3, "four" => 4, _ => 5 };
        static int Digits(Regex shape, string words) => shape.Match(words) is { Success: true } match
            ? int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture) : 0;
        var copiesNextCast = instruction.StartsWith("When you next cast an instant or sorcery spell this turn, copy ",
            StringComparison.Ordinal);
        var draws = Draw().Match(instruction) is { Success: true } draw ? Word(draw.Groups["n"].Value) : 0;
        var (life, scry, surveil) = (Digits(Gain(), instruction), Digits(Scrying(), instruction), Digits(Surveilling(), instruction));
        var milling = Milling().Match(instruction);
        var mill = milling.Success ? Word(milling.Groups["n"].Value) : 0;
        var graveyard = FromGraveyard().Match(instruction);
        var attached = AttachedHostObservations.Read(instruction);
        var returning = Returning().Match(attached is null && !graveyard.Success ? instruction : "");
        var target = returning.Success ? Target().Match(returning.Groups["what"].Value) : null;
        var removing = Removing().Match(instruction);
        var exiling = ExileGraveyardActivation.Of(effect);
        var removal = exiling is null && removing.Success
            ? PrintedGroup.Of(removing.Groups["verb"].Value, removing.Groups["group"].Value) : null;
        var shared = control is not null || exiling is not null || attached is not null ? null : InstructionGame.ReadActivation(instruction)
            ?? (DiscardInstructionGame.Read(instruction) is not null
                || !graveyard.Success && LibraryMoveObserver.Read(instruction) is not null ? new InstructionGame(instruction) : null);
        var interaction = InteractionInstructionGame.Read(instruction);
        var detains = instruction == "Detain target nonland permanent an opponent controls";
        var taps = control is null && attached is null && (instruction.StartsWith("Tap ", StringComparison.Ordinal)
            || instruction.StartsWith("Untap ", StringComparison.Ordinal) && shared?.UntapsSource != true)
            ? TapWordsRead.Of(instruction) : null;
        var phaseOut = instruction.EndsWith(" phases out", StringComparison.Ordinal)
            || instruction.EndsWith(" phase out", StringComparison.Ordinal);
        if (phaseOut && instruction.Contains("target ", StringComparison.OrdinalIgnoreCase))
        {
            var verb = instruction.LastIndexOf(" phase", StringComparison.Ordinal);
            taps = TapWordsRead.Of("Tap " + instruction[..verb]);
        }
        var holds = instruction.StartsWith("Target ", StringComparison.Ordinal) && instruction.EndsWith(Held, StringComparison.Ordinal);
        if (holds) taps = TapWordsRead.Of("Tap t" + instruction[1..^Held.Length]);
        var fights = IsFight(instruction);
        var amount = CountedWords.Of(instruction);
        var gainsPaidToughness = instruction == "You gain life equal to the sacrificed creature's toughness";
        var gainsSourcePower = instruction is "You gain life equal to this creature's power" or "You gain life equal to its power";
        var opponentsLosePaidPower = instruction == "Each opponent loses life equal to the sacrificed creature's power";
        var (tokens, tokenCount, predefined, tokensPerMatch) = ReadTokenBatch(instruction);
        var putting = PuttingFromHand().Match(instruction);
        (string, bool)? fromHand = putting.Success
            ? (putting.Groups["noun"].Value + putting.Groups["size"].Value, putting.Groups["tapped"].Success) : null;
        var commanderDestination = instruction switch
        {
            "Put your commander into your hand from the command zone"
                or "You may put your commander into your hand from the command zone" => ZoneType.Hand,
            "Put a commander you own from the command zone onto the battlefield"
                or "You may put a commander you own from the command zone onto the battlefield" => ZoneType.Battlefield,
            _ => (ZoneType?)null,
        };
        if (draws + life + scry + surveil + mill == 0 && control is null && shared is null && exiling is null && !returning.Success && removal is null && taps is null
            && fromHand is null && amount is null && !gainsPaidToughness && !gainsSourcePower && !opponentsLosePaidPower
            && !graveyard.Success && CopyWords.Of(instruction) is null
            && tokens is null && predefined is null && !copiesNextCast && !fights && commanderDestination is null && !phaseOut
            && attached is null && interaction is null && !detains && !returnsForIndestructible
            && !SimpleActivationGame.ReadsTopExileChoice(effect) && !SimpleActivationGame.ReadsNamedSearch(effect))
            throw new ArgumentException($"'{instruction}' is no instruction these games know.", nameof(line));

        var (mana, tap, self, noun, another) = ("", false, false, (string?)null, false);
        var lifePaid = 0;
        var blight = 0;
        ChosenCost? chosen = null;
        string? removes = null;
        (CounterType, int)? places = null;
        foreach (var cost in costs)
        {
            if (ChosenOf(cost) is { } counted) chosen = counted;
            else if (ActivationCostGame.Removing().IsMatch(cost)) removes = cost;
            else if (ActivationCostGame.Placing().Match(cost) is { Success: true } put)
                places = (ActivationCostGame.CounterOf(put.Groups["counter"].Value), Count(put.Groups["n"].Value));
            else if (Digits(LifePayment(), cost) is > 0 and var payment) lifePaid += payment;
            else if (Digits(BlightPayment(), cost) is > 0 and var counters) blight += counters;
            else if (cost == "{T}") tap = true;
            else if (cost.StartsWith('{')) mana += cost;
            else if (SacrificeOther().Match(cost) is { Success: true } other)
                (noun, another) = (other.Groups["noun"].Value, other.Groups["article"].Value == "another");
            // A source that exiles itself to pay has left the battlefield, as a sacrificed one has (CR 601.2h).
            else if (cost.StartsWith("Sacrifice ", StringComparison.Ordinal)
                // "Exile this artifact", or by the card's name: a capital, where an object to choose starts "a" or a number.
                || cost.StartsWith("Exile this ", StringComparison.Ordinal)
                || cost.StartsWith("Exile ", StringComparison.Ordinal) && char.IsUpper(cost["Exile ".Length])) self = true;
            else throw new ArgumentException($"'{cost}' is no cost these games know.", nameof(line));
        }

        return new PrintedActivation(mana, tap, self, noun, another, draws, life,
            effect.Contains("only as a sorcery", StringComparison.Ordinal),
            effect.Contains("only once each turn", StringComparison.Ordinal),
            scry, surveil, mill, milling.Success && milling.Groups["who"].Value == "Each player mills",
            returning.Success && (returning.Groups["joined"].Success || !target!.Success),
            target is { Success: true }
                ? new ReturnedTarget(target.Groups["upToTwo"].Success ? "creature" : target.Groups["noun"].Value,
                    target.Groups["another"].Success, target.Groups["who"].Value.Trim(), target.Groups["counter"].Success,
                    target.Groups["upToTwo"].Success ? 2 : 1)
                : null,
            effect.Contains("only during your turn", StringComparison.Ordinal)
                || effect.EndsWith("but only during their turn.", StringComparison.Ordinal))
        {
            Removal = removal,
            LifePaid = lifePaid,
            Blight = blight,
            Chosen = chosen,
            CopiesNextCast = copiesNextCast,
            CommanderDestination = commanderDestination,
            Fights = fights,
            PhasesOut = phaseOut,
            PhasesAttachment = phaseOut && (instruction.StartsWith("Equipped creature ", StringComparison.Ordinal)
                || instruction.StartsWith("Enchanted creature ", StringComparison.Ordinal)),
            Removes = removes,
            Places = places,
            Taps = taps,
            Holds = holds,
            Counted = amount,
            GainsPaidToughness = gainsPaidToughness,
            ReturnsForIndestructible = returnsForIndestructible,
            GainsSourcePower = gainsSourcePower,
            OpponentsLosePaidPower = opponentsLosePaidPower,
            FromHand = fromHand,
            Graveyard = graveyard.Success ? (graveyard.Groups["what"].Value, graveyard.Groups["to"].Value) : null,
            Copies = CopyWords.Of(instruction),
            Tokens = tokens,
            TokenCount = tokenCount,
            TokensPerMatch = tokensPerMatch,
            PredefinedBatch = predefined,
            Reduction = ReadReduction(effect),
            EachPlayerDraws = draws > 0 && instruction.StartsWith("Each player draws ", StringComparison.Ordinal),
            TimedTopPlay = SimpleActivationGame.ReadsTopExileChoice(effect),
            GainControl = control,
            SharedInstruction = shared,
            AttachedOperation = attached,
            Interaction = interaction,
            Exiling = exiling,
            Detains = detains,
            RequiredStep = effect.EndsWith("but only during their draw step.", StringComparison.Ordinal) ? StepStateType.Draw
                : effect.EndsWith("but only during any upkeep step.", StringComparison.Ordinal) ? StepStateType.Upkeep : null,
            OnlyYourUpkeep = effect.EndsWith("Activate only during your upkeep.", StringComparison.Ordinal),
        };
    }
}

/// <summary>The target of "Return [another] target [noun] [you control|an opponent controls] [with a counter on it] to its
/// owner's hand."</summary>
internal sealed record ReturnedTarget(string Noun, bool Another, string Who, bool WithCounter, int Max);

/// <summary>One activation of one printed line: the objects its costs ask for, the payment, and every seat before and after.</summary>
internal sealed partial class SimpleActivationGame
{
    private const string Defender = "creature with defender";

    // Each seat's permanents for a group line: the printed types, "black" and "indestructible".
    private static readonly (string Name, string Types, bool Black, bool Indestructible)[] Board =
    [
        ("Sol Ring", "artifacts", false, false), ("Grizzly Bears", "creatures", false, false),
        ("Walking Corpse", "creatures", true, false), ("Seal of Fire", "enchantments", false, false),
        ("Darksteel Myr", "artifacts creatures", false, true), ("Forest", "lands", false, false),
    ];

    // Beside them for a line with a mana value: one of 3 and one of 4.
    private static readonly (string Name, string Types, bool Black, bool Indestructible)[] Beyond =
        [("Glorious Anthem", "enchantments", false, false), ("Hill Giant", "creatures", false, false)];

    private readonly List<(Player Seat, Permanent Permanent, bool Leaves)> _victims = [];
    private bool _sourceLeaves;
    private int _protectionsOffered;
    private Card? _held;
    private Card? _commander;
    private IReadOnlyList<Card> _eligible = [];
    private List<Card> _picked = [];
    private List<Card> _others = [];
    internal int PickCount => _picked.Count;
    private readonly List<Card> _kept = [];

    private readonly TestGame _game;
    private readonly Player _you;
    private readonly Permanent _source;
    private readonly string _line;
    private readonly PrintedActivation _printed;
    private bool CountsLandsForEntry => _printed.FromHand is not null
        && _line.Contains("where X is the number of differently named lands you control", StringComparison.Ordinal);
    private readonly List<Permanent> _fodder = [];
    private Dictionary<Player, Seen> _before = [];
    private object[] _offered = [];
    private bool? _sorcery;
    private bool _activated;
    private bool _usedUp;
    private Permanent[] _tapped = [];
    private Permanent? _chosen;
    private Permanent? _secondReturn;
    private Permanent? _blighted;
    private Permanent? _decoy;
    private Permanent[] _taps = [];
    private Permanent? _phasingHost;
    private Permanent? _activationHost;
    private ZoneType? _sourceZone;
    private bool _sourceWasToken;
    private Dictionary<Player, ICard[]> _libraries = [];
    private readonly List<ICard> _objects = [];
    private Permanent? _tappedSacrificeDecoy;
    private Permanent? _returnPayment;

    private sealed record Seen(int Life, int Hand, int Library, int Graveyard, int Battlefield, int Exile);

    internal SimpleActivationGame(TestGame game, Player you, Permanent source, string line, int? announcedX = null)
    {
        (_game, _you, _source, _line, _printed) = (game, you, source, line, PrintedActivation.Of(line));
        // The returned object can also fire a printed departure ability, which has its own line game (CR 603.2).
        if (_printed.Returns is not null || _printed.ReturnsSelf)
            game.Services.Triggers.AddAbilitySuppression(this, trigger => trigger is TriggeredAbility
            {
                Definition.When: TriggerDef.ObjectLeaves
                {
                    To: DepartureEvent.Leaves or DepartureEvent.LeavesWithoutDying or DepartureEvent.ReturnsToHand,
                },
            } && trigger.Source is Permanent watcher && watcher.Name == source.Name && watcher.Owner == source.Owner);
        AnnouncedX = announcedX ?? (_printed.Removal?.Bound is null ? 3 : PrintedGroup.Value);
    }

    internal PrintedActivation Printed => _printed;

    // A group with a mana value takes another X, so that the board holds both sides of the bound.
    private int AnnouncedX { get; }

    private object? _instructionTarget;
    private Action<int>? _observeInstruction;
    private Action<int>? _ownerReturn;
    private Action<int, bool>? _observeAttachedHost;
    private ObjectRef _sourceBeforePayment;
    private int? _sacrificedPower;
    private int? _sacrificedToughness;
    private int? _sourcePower;
    private Player? _instructionPlayer;
    private QualifiedLibrarySearchObserver? _search;
    private IReadOnlyList<ICard> _searchWitnesses = [];

    internal void RememberTurnChangeSourceBeforeDeparture()
    {
        if (_instructionTarget is ActivationTurnChangeBoard board) board.RememberSourceBeforeDeparture();
    }

    internal void ObserveTurnChangeNow()
    {
        if (_instructionTarget is ActivationTurnChangeBoard board) _observeInstruction = board.Watch(_sacrificedPower);
    }

    internal int LifeGained => _sacrificedToughness ?? _sourcePower
        ?? (_printed.Counted is not { } counted ? _printed.Life
            : counted.Does(counted.Count(_game, _you, _source)).YourLife);

    private int LifeChange(Player seat, int? life = null, int lossMultiplier = 1)
    {
        if (ReferenceEquals(seat, _you)) {
            var yours = life ?? LifeGained;
            return (yours < 0 ? yours * lossMultiplier : yours) - _printed.LifePaid;
        }
        if (_printed.Counted is { } counted && (counted.LosesEachPlayer
            || (counted.TargetsPlayer ? ReferenceEquals(seat, _instructionTarget) : _game.Game.AreOpponents(_you.Id, seat.Id))))
            return counted.Does(counted.Count(_game, _you, _source)).OpponentsLife * lossMultiplier;
        return _printed.OpponentsLosePaidPower && _game.Game.AreOpponents(_you.Id, seat.Id) ? -(_sacrificedPower ?? 0) * lossMultiplier : 0;
    }

    internal IReadOnlyList<Permanent> Fodder => _fodder;

    /// <summary>The objects and resources the printed costs ask for, one object more than the sacrifice takes.</summary>
    private TopTakeObserver? _topTake;
    private TopOrderObserver? _topOrder;
    private LookAssignmentsObserver? _assignments;

    internal void Arrange(bool withMana = true, bool opposingHost = false)
    {
        if (_printed.ReturnsForIndestructible)
            _returnPayment = (Permanent)_game.Place(_you, "Grizzly Bears");
        if (_printed.Blight > 0)
            _blighted = _game.Place(_you, (Permanent)DefinitionBuild.Build(
                CardDefinition.Creature("Blight fixture", "{1}", 2, _printed.Blight + 3).Build(), _you));
        // Cards to draw, look at and mill; every seat where the words name every player.
        foreach (var seat in _printed.EachPlayerMills || _printed.EachPlayerDraws ? _game.Players : [_you])
            for (var i = 0; i < 8; i++) _game.Place(seat, "Island", ZoneType.Library);
        if (_printed.Noun is { } noun)
            for (var i = 0; i < 2; i++) _fodder.Add(Matching(noun, i));
        if (_printed.Chosen is { } counted) ArrangeObjects(counted);
        if (_printed.Removes is { } remove) ActivationCostGame.Stock(_source, [remove]);
        if (_printed.Removal is { } removal) ArrangeGroup(removal);
        _printed.Counted?.Arrange(_game);
        _printed.TokenCount?.Arrange(_game);
        if (_printed.CommanderDestination is not null)
        {
            _commander = CommanderToHandInAGameTests.Designate(_game, _you);
            _game.Script(_you).QueueFromPile(_commander);
        }
        if (_printed.FromHand is { } put)
        {
            // A card of the kind and one that is not in your hand, and one of the kind in every other hand.
            var (match, miss) = HandCards.Of(put.Noun);
            _held = HandCards.Hold(_game, _you, match);
            _kept.Add(HandCards.Hold(_game, _you, miss));
            foreach (var seat in _game.Players.Where(p => !ReferenceEquals(p, _you))) _kept.Add(HandCards.Hold(_game, seat, match));
            if (CountsLandsForEntry)
            {
                _game.Place(_you, "Forest");
                _game.Place(_you, "Forest");
                _game.Place(_you, "Island");
            }
        }
        var payableMana = ArrangeReducedPrice().Replace("{X}", $"{{{AnnouncedX}}}", StringComparison.Ordinal);
        if (withMana && payableMana.Length > 0) ManaPayment.Add(_game, _you, ManaPayment.Pay(payableMana, 0, 0).Units);
        _source.ClearSummoningSickness();
        if (_printed.SharedInstruction is { UntapsSource: true } && !_printed.TapsSource) _source.Tap();
        if (_printed.SharedInstruction is { BecomesEnchantment: true }) InstructionGame.Wake(_game, _source);
        // A source whose size is the cards in hand (CR 704.5f) needs one.
        if (_source.IsEffectivelyCreature() && _source.GetEffectiveToughness() <= 0) _game.Place(_you, "Island", ZoneType.Hand);
        // An Aura attached to nothing is put into the graveyard (CR 704.5m).
        if (_source.HasSubtype(CardSubtype.Aura) && _source.AttachedTo is null)
        {
            var hostController = _printed.AttachedOperation is not null && (opposingHost || _game.Players.Count >= 4)
                ? InstructionGame.Opponent(_game, _you) : _you;
            _source.AttachTo((Permanent)_game.Place(hostController, "Hill Giant"));
        }
        if (_printed.AttachedOperation is { } attached)
        {
            _activationHost = _source.AttachedTo ?? (Permanent)_game.Place(_you, "Hill Giant");
            if (_source.AttachedTo is null) _source.AttachTo(_activationHost);
            if (attached.Action == AttachedHostObservation.Untap) _activationHost.Tap();
            if (attached.Action == AttachedHostObservation.Tap && _activationHost.IsTapped) _activationHost.Untap();
        }
        if (_printed.PhasesAttachment)
        {
            _phasingHost = _source.AttachedTo ?? (Permanent)_game.Place(_you, "Grizzly Bears");
            if (_source.AttachedTo is null) _source.AttachTo(_phasingHost);
        }
        if (_printed.Returns is { } returned) ArrangeTarget(returned);
        if (_printed.Graveyard is { } graveyard)
        {
            // A second line watching the sacrifice resolves above the activation (CR 603.3).
            // Isolate this instruction here. SacrificeAlsoTriggersTheSource plays both together.
            _game.Services.Triggers.AddAbilitySuppression(this, ability => ability is TriggeredAbility
                { Source: var by, Program: TriggerProgram.FrameProgram { Frame.When: TriggerDef.ObjectLeaves } }
                && ReferenceEquals(by, _source));
            GraveyardReturnSpellGame.Stock(_game);
            foreach (var seat in _game.Players)
                foreach (var name in new[] { "Myr Retriever", "Defiant Falcon", "Colossal Dreadmaw", "Reach Through Mists" })
                    _game.Place(seat, name, ZoneType.Graveyard);
            _eligible = GraveyardReturnSpellGame.Named(_you, graveyard.Words);
            _picked = GraveyardReturnSpellGame.Pick(_eligible, graveyard.Words);
            _picked.Should().NotBeEmpty(_line);
            _others = GraveyardReturnSpellGame.Others(_game, _picked);
        }
        // A card's own "whenever another Spirit you control enters" line is its own family's games' (Drogskol Cavalry).
        if (_printed.Tokens is not null)
            _game.Services.Triggers.AddAbilitySuppression(this, ability => ability is TriggeredAbility { Source: Permanent by }
                && by.Name == _source.Name);
        if (_printed.Copies is { } copy) ArrangeCopied(copy);
        if (_printed.Fights) ArrangeFight();
        if (_printed.GainControl is { } control)
        {
            _instructionTarget = GainControlInstructionGame.TargetsObject(control)
                ? GainControlInstructionGame.PutTarget(_game, _you, control) : _source;
            _ownerReturn = GainControlInstructionGame.ArrangeOwnerReturn(_game, control);
        }
        if (_printed.SharedInstruction is { } instruction)
        {
            if (instruction.Words.StartsWith("Switch ", StringComparison.OrdinalIgnoreCase))
                SwitchPowerAndToughnessInstructionGame.Stock(_game);
            FixedGroupDamageWords.Read(instruction.Words)?.Arrange(_game, _you);
            instruction.Keyword?.Arrange(_game, _you);
            if (instruction.Keyword?.Game is GoadKeywordGame) _game.Place(_you, "Grizzly Bears");
            if (instruction.Discarding is not null) DiscardInstructionGame.FillHands(_game);
            if (QualifiedLibrarySearchObserver.Reads(instruction.Words))
            {
                _search = new QualifiedLibrarySearchObserver(instruction.Words);
                _searchWitnesses = _search.Arrange(_game, _you, resolutions: 1);
            }
            instruction.LibraryMove?.Stock(_game, _you);
            if (instruction.MillPick) MillHandWitness.Stock(_game, _you, instruction.Words);
            if (TopOrderObserver.Reads(instruction.Words))
            {
                _topOrder = new(_game, _you, instruction.Words);
                _topOrder.Stock();
            }
            if (TopTakeObserver.Reads(instruction.Words)) _topTake = new(_game, _you, instruction.Words, x: AnnouncedX);
            if (LookAssignmentsObserver.Reads(instruction.Words))
            {
                LookAssignmentsObserver.Stock(_game, _you, instruction.Words);
                _assignments = new(_game, _you, instruction.Words, x: AnnouncedX);
            }
            if (instruction.CountedDamage is { } damage)
            {
                damage.Count.Arrange(_game);
                damage.ArrangeGroup(_game, _you);
            }
            _instructionTarget = instruction.DamageShield is { } shield ? shield.Arrange(_game, _you)
                : instruction.CountedDamage is { Aims: true } shot
                ? shot.Target(_game, _you, InstructionGame.Opponent(_game, _you))
                : instruction.LibraryMove is { } libraryMove
                ? libraryMove.HasTarget ? libraryMove.Target(_game, _you, InstructionGame.Opponent(_game, _you), 0) : null
                : instruction.AttachmentTarget is not null ? instruction.PutAttachmentTarget(_game, _you, _source)
                : DeclarationWitness.Reads(instruction.Words) ? new DeclarationActivationBoard(_game, _you, _source, instruction.Words)
                : ColorChangeWitness.Read(instruction.Words) is { TargetsOnlySpell: true }
                ? ColorChangeWitness.PutSpell(_game, InstructionGame.Opponent(_game, _you))
                : instruction.ChangesThisTurn ? instruction.TurnChangeBoard(_game, _you, _source)
                : instruction.PermanentTarget is not null ? instruction.PutTarget(_game, _you, 6)
                : instruction.TargetsPlayer ? InstructionGame.Opponent(_game, _you) : null;
            if (instruction.FormTarget == "attacking creature" && _instructionTarget is Permanent attacker)
            {
                attacker.ClearSummoningSickness();
                using var scope = _game.Game.EnterScope();
                LiveAttack.Declare(InstructionGame.Opponent(_game, _you), _you, attacker);
            }
            if (instruction.ChoosesBaseValue)
                _instructionTarget = _game.Place(InstructionGame.Opponent(_game, _you), "Air Elemental");
            if (instruction.CountsTowns)
            {
                foreach (var town in InstructionGame.TownsInSizeGame) _game.Place(_you, town);
                _game.Place(_you, "Forest");
                _game.Place(InstructionGame.Opponent(_game, _you), "Adventurer's Inn");
            }
        }
        ArrangeSearchOrPlay();
        if (_printed.Counted is { TargetsPlayer: true }) _instructionTarget = InstructionGame.Opponent(_game, _you);
        if (_printed.Exiling is { } exiling) _instructionTarget = exiling.Arrange(_game, _you);
        if (_printed.Detains)
        {
            var opponent = _game.Players.Last(seat => seat != _you);
            _game.Place(opponent, "Grizzly Bears");
            _instructionTarget = _game.Place(opponent, "Manalith");
        }
        if (_printed.Taps is { } words)
            _taps = words.Put(_game, words.SideOf(_game, _you), words.Count + 1);
        if (_printed.OnlyYourUpkeep) _game.SetTurn(_you, StepStateType.Upkeep);
        else if (_printed.RequiredStep is { } step) _game.SetTurn(_you, step);
        else if (_printed.OnlyYourTurn || _printed.SorcerySpeed) _game.SetTurn(_you);
    }

    /// <summary>The objects the payer is told to choose: as many as the words count.</summary>
    internal IReadOnlyList<ICard> Objects => _objects.Take(_printed.Chosen?.Count ?? 0).ToArray();

    /// <summary>The object the cost does not take.</summary>
    internal IEnumerable<ICard> Spare => _printed.Chosen is { } cost ? _objects.Skip(cost.Count) : [];

    // One more object than the cost takes, so that the payer is asked which.
    private void ArrangeObjects(ChosenCost cost)
    {
        for (var i = 0; i <= cost.Count; i++)
            _objects.Add(cost.Kind == "discard"
                ? _game.Place(_you, "Grizzly Bears", ZoneType.Hand)
                : TapNouns.Fodder(_game, _you, cost.Noun, i));
        if (cost.Kind == "sacrifice" && cost.Noun.StartsWith("untapped ", StringComparison.Ordinal))
        {
            _tappedSacrificeDecoy = TapNouns.Fodder(_game, _you, cost.Noun, cost.Count + 1);
            _tappedSacrificeDecoy.Tap();
        }
    }

    // CR 601.2h: each chosen object is where the cost puts it, and the one not chosen has not moved.
    private void CheckChosen(bool redirected = false)
    {
        if (_printed.Chosen is not { } cost) return;
        var spare = _objects[cost.Count];
        if (cost.Kind == "tap")
        {
            Objects.Cast<Permanent>().Should().OnlyContain(p => p.IsTapped && p.Zone == ZoneType.Battlefield, _line);
            ((Permanent)spare).IsTapped.Should().BeFalse(_line);
            return;
        }

        var to = cost.Kind == "return" ? ZoneType.Hand : redirected ? ZoneType.Exile : ZoneType.Graveyard;
        Objects.Should().OnlyContain(c => c.Zone == to, _line);
        spare.Zone.Should().Be(cost.Kind == "discard" ? ZoneType.Hand : ZoneType.Battlefield, _line);
    }

    // What the costs themselves move into or out of the payer's hand.
    private int HandFromCosts(Player seat) => !ReferenceEquals(seat, _you) ? 0 : _printed.Chosen switch
    {
        { Kind: "discard", Count: var n } => -n,
        { Kind: "return", Count: var n } => n,
        _ => 0,
    };

    private IEnumerable<Permanent> ExpectedTaps() =>
        (_printed.TapsSource ? new[] { _source } : [])
            .Concat(_printed.Chosen?.Kind == "tap" ? Objects.Cast<Permanent>() : []);

    // The permanent the words name, on the side they name, and one they do not name: the other side's for a controller, and
    // otherwise a permanent of a kind the noun does not hold.
    private void ArrangeTarget(ReturnedTarget returned)
    {
        var foe = _game.Players.First(p => !ReferenceEquals(p, _you));
        var side = returned.Who is "you control" or "you own" or "you both own and control" ? _you : foe;
        // "Nonland permanent": an artifact is one.
        var noun = returned.Noun == "nonland permanent" ? "artifact" : returned.Noun;
        _chosen = noun switch
        {
            "nonsnow land" => (Permanent)_game.Place(side, "Forest"),
            "green or blue creature" => (Permanent)_game.Place(side, "Grizzly Bears"),
            "commander" => (Permanent)_game.Place(side, "Isamaru, Hound of Konda"),
            _ => TapNouns.Fodder(_game, side, noun, 3),
        };
        if (noun == "commander")
        {
            _game.Game.Commanders.Designate(_chosen, _you, EmbeddedCardRepository.Shared);
            _game.Script(_you).QueueYesNo(false);
            _game.Services.Effects.Register(ControlEffects.Gain(_chosen, foe));
        }
        if (returned.Max == 2) _secondReturn = (Permanent)_game.Place(_you, "Hill Giant");
        if (returned.WithCounter) Majik.Core.Services.CountersService.Add(_chosen, Majik.Core.Counters.CounterType.PlusOnePlusOne, 1);
        _decoy = noun switch
        {
            "nonsnow land" => (Permanent)_game.Place(side, "Snow-Covered Forest"),
            "green or blue creature" => (Permanent)_game.Place(side, "Elite Vanguard"),
            "commander" => (Permanent)_game.Place(side, "Kemba, Kha Regent"),
            _ => returned.WithCounter ? TapNouns.Fodder(_game, foe, noun, 4)
                : returned.Who.Length > 0 ? TapNouns.Fodder(_game, ReferenceEquals(side, _you) ? foe : _you, noun, 4)
                : returned.Noun == "permanent" ? null
                // A subtype's decoy is a creature without it, so a reading of any creature shows.
                : returned.Noun is not ("creature" or "artifact" or "enchantment" or "land") ? TapNouns.Fodder(_game, foe, "creature", 4)
                : (Permanent)_game.Place(foe, returned.Noun == "land" ? "Ornithopter" : "Island"),
        };
    }

    private void ArrangeGroup(PrintedGroup removal)
    {
        bool Takes(IEnumerable<string> types, bool black, bool indestructible) =>
            types.Intersect(removal.Nouns).Any() && !(removal.Nonland && types.Contains("lands"))
            && (black || !removal.Black) && (removal.Exiles || !indestructible);
        var damaged = removal.Damaged ? _game.Players.First(p => !ReferenceEquals(p, _you)) : null;
        foreach (var seat in _game.Players)
            foreach (var (name, types, black, indestructible) in removal.Bound is null ? Board : Board.Concat(Beyond))
            {
                var placed = _game.Place(seat, name) as Permanent ?? throw new InvalidOperationException(name);
                _victims.Add((seat, placed, Takes(types.Split(' '), black, indestructible)
                    && removal.Admits(placed.GetEffectiveManaValue()) && (damaged is null || ReferenceEquals(seat, damaged))));
            }
        if (removal.Bound?.Counter is { } word)
            using (_game.Game.EnterScope())
                Majik.Core.Services.CountersService.Add(_source, ActivationCostGame.CounterOf(word), PrintedGroup.Value);
        if (damaged is not null)
            using (_game.Game.EnterScope())
                Majik.Core.Effects.DamageFunnel.Deal(damaged, 1, _source, combat: true);
        var own = new[] { (CardType.Artifact, "artifacts"), (CardType.Creature, "creatures"),
            (CardType.Enchantment, "enchantments"), (CardType.Land, "lands") }
            .Where(type => _source.HasType(type.Item1)).Select(type => type.Item2);
        _sourceLeaves = !removal.Other && !_printed.SacrificesSource && !removal.Damaged
            && removal.Admits(_source.GetEffectiveManaValue()) && Takes(own, black: false, indestructible: false);
    }

    /// <summary>How many permanents the words take off the battlefield as the ability resolves.</summary>
    /// <summary>The permanents chosen as the targets of a tap or untap.</summary>
    internal Permanent[] Chosen => _printed.Taps is { } words ? [.. _taps.Take(words.Count)] : [];

    internal int Leaving => _victims.Count(victim => victim.Leaves) + (_sourceLeaves ? 1 : 0);

    // Each permanent the words take is in its owner's graveyard or exile; every other one stays (CR 400.3, 701.8a, 701.13a).
    private void CheckGroup(bool redirected)
    {
        if (_printed.Removal is not { } removal) return;
        var to = removal.Exiles != redirected ? ZoneType.Exile : ZoneType.Graveyard;
        foreach (var (seat, permanent, leaves) in _victims)
            permanent.Zone.Should().Be(leaves ? to : ZoneType.Battlefield, $"{seat.Name}'s {permanent.Name}: {_line}");
        if (_sourceLeaves) _source.Zone.Should().Be(to, _line);
    }

    private Permanent Matching(string noun, int index)
    {
        noun = noun.StartsWith("creature or token", StringComparison.Ordinal) ? "creature or token" : noun;
        if (noun == "creature or enchantment") return ActivationCostGame.Fodder(_game, _you, index == 0 ? "creature" : "enchantment");
        return noun == Defender
            ? (Permanent)_game.Place(_you, "Wall of Omens")
            : TapNouns.Fodder(_game, _you, noun, index);
    }

    /// <summary>The installed ability of this line.</summary>
    internal ActivatedAbility? Ability()
    {
        var activated = _source.Abilities.OfType<ActivatedAbility>().ToArray();
        if (_printed.CopiesNextCast)
            return activated.SingleOrDefault(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.CopyNextInstantOrSorcery });
        if (_printed.Copies is not null)
            return activated.SingleOrDefault(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.BecomeCopy });
        if (_printed.Exiling is not null)
            return activated.SingleOrDefault(a => a.Definition is ActivatedAbilityDef
                { Effect: EffectDef.ExileFromGraveyards or EffectDef.ExileTargetThenByType } frame && Render(frame) == _line);
        if (_printed.TimedTopPlay)
            return activated.SingleOrDefault(a => a.Definition is ActivatedAbilityDef { Effect: EffectDef.ExileTopForPlay });
        if (_printed.Interaction is not null)
            return activated.FirstOrDefault(a => a.Definition is ActivatedAbilityDef frame && Render(frame) == _line);
        if (_printed.Detains)
            return activated.SingleOrDefault(a => a.Definition is ActivatedAbilityDef
                { Effect: EffectDef.KeywordAction { Action: KeywordActionKind.Detain } });
        if (_printed.SharedInstruction is { AddsABlock: false } || _printed.AttachedOperation is not null)
            return activated.FirstOrDefault(a => a.Definition is ActivatedAbilityDef frame
                && InstructionRows.Of(frame.Effect, frame.Targets, InstructionHost.Activation,
                    // CR 107.3a: an activation that pays {X} offers it.
                    TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.It | TriggerOffer.Host
                    | TriggerOffer.AnnouncedX) is not null
                && Render(frame) == _line);
        var matching = activated.Where(a => a.Definition is ActivatedAbilityDef
            { Effect: EffectDef.Draw or EffectDef.GainLife or EffectDef.LibraryLook or EffectDef.Mill
                or EffectDef.CreateCreatureTokens or EffectDef.CreatePredefinedTokens { Creator: null, Count: not QuantityDef.Fixed }
                or EffectDef.ReturnFromGraveyard or EffectDef.MayPutFromHand or EffectDef.Tap
                or EffectDef.Untap
                or EffectDef.DoesNotUntapNextStep or EffectDef.Destroy or EffectDef.Exile or EffectDef.ReturnSelfToOwnersHand
                or EffectDef.ReturnToOwnersHand or EffectDef.Fight or EffectDef.PhaseOut or EffectDef.BlockCapacityThisTurn } frame
            && (_printed.Taps is not { } tap || frame.Targets is [var target]
                && (tap.CountIsX ? target.CountIsX : target.Max == tap.Count))
            && Render(frame) == _line).ToArray();
        return matching.FirstOrDefault() ?? (activated is [var only] ? only : null);
    }

    private static string? Render(ActivatedAbilityDef frame)
    {
        try
        {
            return ActivatedFrameFamily.Render(frame with { SourceParagraph = null }, Grammar.Engine.Start(), (effect, renderer) =>
                InstructionRows.Render(effect, renderer) ?? renderer.Render(NodeKind.Effect, effect));
        }
        catch (InvalidOperationException)
        {
            // An ability on a different build route can hold a target with no definition spelling.
            return null;
        }
    }

    private void QueueChosenCost()
    {
        if (_printed.Chosen is { } counted)
        {
            // Asked once for all of them, or once for each: every answer picks from the chosen ones.
            var left = Objects.ToList();
            for (var i = 0; i < counted.Count; i++)
                _game.Script(_you).QueueChoice(candidates =>
                {
                    if (_tappedSacrificeDecoy is { } tapped)
                        candidates.Should().NotContain(tapped, "a tapped creature cannot pay an untapped sacrifice cost");
                    var picks = left.Where(card => candidates.Contains(card)).ToList();
                    left.RemoveAll(picks.Contains);
                    return [.. picks];
                });
        }
    }

    // Use the same targets and costs in every window. A missing answer could
    // otherwise look like a refusal of an activation with legal targets.
    private void QueueAnswers()
    {
        // The costs are asked for in the order they are printed (CR 601.2h).
        var chosenFirst = _printed.Chosen is not null
            && _line.IndexOf("Discard a card", StringComparison.Ordinal) is var discard and >= 0
            && discard < _line.IndexOf("Sacrifice ", StringComparison.Ordinal);
        if (chosenFirst) QueueChosenCost();
        if (_fodder.Count > 0)
            _game.Script(_you).QueueChoice(candidates =>
            {
                _offered = [.. candidates];
                return [_fodder[0]];
            });
        if (!chosenFirst) QueueChosenCost();
        if (_returnPayment is { } payment)
        {
            _game.Script(_you).QueueYesNo(true);
            _game.Script(_you).QueueChoice(candidates =>
            {
                candidates.Should().Contain(payment, _line).And.NotContain(_source, _line);
                return [payment];
            });
        }
        if (_blighted is { } blighted)
            _game.Script(_you).QueueChoice(candidates =>
            {
                candidates.Should().Contain(blighted);
                return [blighted];
            });
        QueueFighters();
        if (_instructionTarget is ActivationTurnChangeBoard board)
        {
            board.Choose();
            if (board.Choices.Count > 0) _game.Script(_you).QueueTargets([.. board.Choices]);
        }
        else if (_printed.SharedInstruction is { AttachmentTarget: not null } attach)
            attach.QueueAttachmentTarget(_game, _you, _source, _instructionTarget!);
        else if (_instructionTarget is DeclarationActivationBoard declaration) declaration.Choose();
        else if (_instructionTarget is ICard[] graveyardCards) _game.Script(_you).QueueTargets(graveyardCards);
        else if (_printed.Detains && _instructionTarget is { } detained)
            _game.Script(_you).OtherTargets = request =>
            {
                request.LegalCandidates.Should().Contain(detained, "detain may target a noncreature nonland permanent");
                return [detained];
            };
        else if (_instructionTarget is not null && _printed.SharedInstruction is { CreatesRole: true } role)
            _game.Script(_you).QueueTargetChoice(request =>
            {
                if (role.Words.Contains("another target", StringComparison.Ordinal))
                    Assert.DoesNotContain(_source, request.LegalCandidates);
                Assert.Contains(_instructionTarget, request.LegalCandidates);
                return [_instructionTarget];
            });
        else if (_printed.GainControl is { } control)
        {
            GainControlInstructionGame.QueuePlayer(_game, _you, control);
            if (GainControlInstructionGame.TargetsObject(control)) _game.Script(_you).QueueTargets([_instructionTarget!]);
        }
        else if (_instructionTarget is not null) _game.Script(_you).QueueTargets([_instructionTarget]);
        if (_chosen is not null) _game.Script(_you).QueueTargets(_secondReturn is null ? [_chosen] : [_chosen, _secondReturn]);
        if (_taps.Length > 0) _game.Script(_you).QueueTargets([.. _taps.Take(_printed.Taps!.Count)]);
        if (_picked.Count > 0) _game.Script(_you).QueueTargets([.. _picked]);
    }

    internal async Task CheckSharedTapCostAsync()
    {
        if (_source.Abilities.OfType<ManaAbility>()
                .FirstOrDefault(mana => mana.TapsAsCost && mana.ExtraCost is null) is not { } tapForMana
            || ConditionArrangement.PrintedCondition(_line, _source) is not { } condition
            || Ability() is not { } ability) return;

        if (!condition.Holds(_source, _you))
            ConditionArrangement.Satisfy(_game, _you, _source, condition.AsFilter());
        // CR 602.2b, 605.3a: paying the mana ability with this permanent's tap leaves it unavailable for the other cost.
        bool Offered() => PriorityLegalActions.Build(_game.Context(_you), _game.Services.Effects)
            .ActivatableAbilities.Any(item => item.AbilityId == ability.Id);
        Offered().Should().BeTrue(_line);
        (await _game.ActAsync(_you, new PriorityAction.ActivateManaAbility(_source, tapForMana))).Should().BeTrue();
        Offered().Should().BeFalse(_line);
    }

    // CR 602.5b, 602.5d. Both riders exclude another player's turn. Only
    // sorcery timing excludes the controller's own upkeep.
    private async Task CheckTimingAsync(ActivatedAbility ability)
    {
        bool Offered() => PriorityLegalActions.Build(_game.Context(_you), _game.Services.Effects)
            .ActivatableAbilities.Any(item => item.AbilityId == ability.Id);

        async Task Refused()
        {
            Offered().Should().BeFalse(_line);
            QueueAnswers();
            (await _game.ActivateAsync(_you, ability)).Should().BeFalse(_line);
            _game.Script(_you).DiscardQueuedAnswers();
        }

        _game.SetTurn(_game.Players.First(p => !ReferenceEquals(p, _you)),
            _printed.OnlyYourUpkeep ? StepStateType.Upkeep : StepStateType.PreCombatMain);
        await Refused();
        _game.SetTurn(_you, StepStateType.Upkeep);
        if (_printed.SorcerySpeed) await Refused();
        else Offered().Should().BeTrue(_line);
        _game.SetTurn(_you);
        if (_printed.OnlyYourUpkeep) await Refused();
        if (_printed.OnlyYourUpkeep) _game.SetTurn(_you, StepStateType.Upkeep);
        Offered().Should().BeTrue(_line);
    }

    // A look is left to the scripted seat's default: scry puts every card it sees on the bottom, surveil into the
    // graveyard, so that a look that did not happen shows.
    internal async Task<bool> ActivateAsync(ActivatedAbility ability, object? target = null, bool checkOffer = false,
        Action? queueTargets = null)
    {
        if (ConditionArrangement.PrintedCondition(_line, _source) is { } condition)
        {
            var filter = condition.AsFilter();
            var restore = condition.Holds(_source, _you) ? ConditionArrangement.Deny(_game, _you, _source, filter) : null;
            await CheckRejectedCondition();
            if (condition is ConditionDef.YouControl { Filter: ObjectFilter.ToughnessCompared { AtLeast: true, Value: 4 } })
            {
                var below = CardDefinition.Creature("Fixture Toughness Three", "", 1, 3).Build();
                var creature = _game.Place(_you, (Card)DefinitionBuild.Build(below, _you));
                await CheckRejectedCondition();
                _game.Leave(creature, ZoneType.Exile);
            }
            restore?.Invoke();
            if (condition is ConditionDef.PlayerCount { Who: ConditionDef.CountSubject.You,
                Measure: ConditionDef.CountMeasure.Hand, Comparison: ConditionDef.CountComparison.Exactly } hand)
            {
                // CR 602.5b: a hand one card short or one card over does not pay for the activation.
                foreach (var count in new[] { hand.Count - 1, hand.Count + 1 }.Where(count => count >= 0))
                {
                    var resetHand = ConditionArrangement.SetHand(_game, _you, count);
                    await CheckRejectedCondition();
                    resetHand();
                }
            }

            async Task CheckRejectedCondition()
            {
                condition.Holds(_source, _you).Should().BeFalse(_line);
                if (checkOffer) IsOffered().Should().BeFalse(_line);
                QueueAnswers();
                if (_printed.Mana.Contains("{X}", StringComparison.Ordinal)) _game.Script(_you).QueueX(AnnouncedX);
                await ConditionArrangement.RefusesActivation(_game, _you, _source, ability, _line);
                _game.Script(_you).DiscardQueuedAnswers();
            }
            if (!condition.Holds(_source, _you)) ConditionArrangement.Satisfy(_game, _you, _source, filter);
            condition.Holds(_source, _you).Should().BeTrue(_line);
            if (checkOffer) IsOffered().Should().BeTrue(_line);
        }
        var resolved = false;
        var interaction = _printed.Interaction;
        var interactionBoard = interaction?.Arrange(_game, _you, _source, () => resolved);
        if (interactionBoard is not null && interaction is { IsShield: false })
            _instructionTarget = interactionBoard.Chosen.Single();
        _libraries = _game.Players.ToDictionary(p => p, p => p.Zones.Library.GetCards().ToArray());
        _sorcery = ability.IsSorcerySpeed;
        _before = _game.Players.ToDictionary(p => p, Look);
        _sourceWasToken = _source.IsToken;
        RememberPermanents();
        if (_printed.OnlyYourTurn || _printed.SorcerySpeed || _printed.OnlyYourUpkeep) await CheckTimingAsync(ability);
        queueTargets?.Invoke();
        if (interaction is { IsShield: true }) interactionBoard?.QueueTargets(_game.Script(_you));
        if (target is not null) _game.Script(_you).QueueTargets([target]);
        QueueAnswers();
        if (_printed.Mana.Contains("{X}", StringComparison.Ordinal)) _game.Script(_you).QueueX(AnnouncedX);
        if (_instructionTarget is not ActivationTurnChangeBoard)
            _observeInstruction = _topOrder?.Watch() ?? _printed.SharedInstruction?.Watch(_game, _you, _source, _instructionTarget)
                ?? _printed.Exiling?.Watch(_game, _you, _source);
        if (_printed.SharedInstruction is { GivesYourCreaturesEveryType: true } types)
            _observeInstruction = WatchGroupSize(types.Words);
        if (_printed.GainControl is { } control && _instructionTarget is Permanent taken)
            _observeInstruction = _ownerReturn ?? GainControlInstructionGame.Observe(_game, _you, _source, control, taken,
                testSourceDuration: true);
        if (_printed.Detains && _instructionTarget is Permanent detained)
            _observeInstruction = _ =>
            {
                _game.Services.Effects.HasRestriction(detained, CombatRestriction.CannotAttack).Should().BeTrue();
                _game.Services.Effects.HasRestriction(detained, CombatRestriction.CannotBlock).Should().BeTrue();
                detained.Abilities.OfType<IManaAbility>().Should().NotBeEmpty()
                    .And.OnlyContain(mana => ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana));
            };
        if (interaction is not null)
            _observeInstruction = times =>
            {
                if (interactionBoard is null) InteractionInstructionGame.Prevented(_game, _you, times);
                else
                {
                    resolved = times > 0;
                    interactionBoard.Then().GetAwaiter().GetResult();
                    interactionBoard.Observe().Should().Be(interactionBoard.ExpectedResult(), _line);
                }
            };
        var tapped = _game.Record<PermanentTappedEvent>();
        var before = _printed.Places is { } cost ? _source.Counters.Count(cost.Type) : 0;
        _sourceBeforePayment = _source.Ref;
        if (_printed.GainsSourcePower) _sourcePower = ObjectAmountWitness.MeasurePayment(_game, _source);
        if (_printed.SacrificesSource) RememberTurnChangeSourceBeforeDeparture();
        if (_line.Contains("the sacrificed creature's power", StringComparison.Ordinal) && _fodder.Count > 0)
            _sacrificedPower = ObjectAmountWitness.MeasurePayment(_game, _fodder[0]);
        if (_printed.GainsPaidToughness)
        {
            var payment = _fodder[0];
            ObjectAmountWitness.SeparateBody(_game, payment);
            _sacrificedToughness = Math.Max(0, payment.GetEffectiveToughness());
        }
        _activated = await _game.ActivateAsync(_you, ability);
        if (_activated)
        {
            // A paid tap is observable now even if the tapped creatures die in the effect.
            if (_printed.Chosen?.Kind == "tap") CheckChosen();
            ObserveGroupDamageNow();
        }
        if (_activated && interactionBoard?.Named is { } legal)
            _game.Script(_you).TargetRequestsSeen[^1].LegalCandidates.Should().BeEquivalentTo(legal, _line);
        if (_activated && _printed.SharedInstruction is { UntapsSource: true } untap)
            _observeInstruction = untap.Watch(_game, _you, _source, null);
        if (_activated && _printed.AttachedOperation is { } attached && _activationHost is { } host)
            _observeAttachedHost = AttachedHostObservations.Watch(attached.Action, _game, _source, host);
        if (_activated && _instructionTarget is ActivationTurnChangeBoard turnChange)
        {
            if (turnChange.HasTargets)
                _game.Script(_you).TargetRequestsSeen[^1].LegalCandidates.Should().BeEquivalentTo(turnChange.Offered, _line);
            ObserveTurnChangeNow();
        }
        ReadBatchSize();
        if (_activated && _printed.SharedInstruction?.Keyword is { Game: GoadKeywordGame, Target: "creature" or "creature an opponent controls" } goad)
        {
            var offered = _game.Script(_you).TargetRequestsSeen[^1].LegalCandidates;
            offered.OfType<Permanent>().Any(card => card.Controller == _you).Should().Be(goad.Target == "creature", _line);
        }
        if (_activated && _printed.SharedInstruction is { TargetsPlayer: true } instruction)
        {
            var request = _game.Script(_you).TargetRequestsSeen[^1];
            request.LegalCandidates.Should().BeEquivalentTo(
                _game.Players.Where(seat => !instruction.TargetsOpponent || seat != _you), _line);
        }
        if (_activated && _printed.Counted is { TargetsPlayer: true } counted)
            _game.Script(_you).TargetRequestsSeen[^1].LegalCandidates.Should().BeEquivalentTo(
                _game.Players.Where(seat => !counted.TargetsOpponent || _game.Game.AreOpponents(_you.Id, seat.Id)), _line);
        if (_printed.Places is { } placement)
            _source.Counters.Count(placement.Type).Should().Be(before + (_activated ? placement.Count : 0), _line);
        if (_picked.Count > 0 && _activated)
        {
            var request = _game.Script(_you).TargetRequestsSeen[^1];
            request.LegalCandidates.OfType<Card>().Should().BeEquivalentTo(_eligible, _line);
            request.MaxTargets.Should().Be(GraveyardReturnSpellGame.Most(_printed.Graveyard!.Value.Words));
        }
        _tapped = [.. tapped.Select(e => e.Permanent)];
        _usedUp = ability.IsUsedUpOnTurn(_game.Context(_you).TurnNumber);
        _game.Script(_you).DiscardQueuedAnswers();
        if (_activated)
        {
            if (_printed.SharedInstruction is { } shared) ColorChangeWitness.Read(shared.Words)?.Queue(_game, _you);
            QualifiedLibrarySearchObserver.Queue(_game, _you, _searchWitnesses);
            _topTake?.Queue();
            _topOrder?.Queue();
            _assignments?.Queue();
        }
        // CR 608.2d: asked as the ability resolves.
        if (_activated && _printed.SharedInstruction is { ChoosesBaseValue: true })
            _game.Script(_you).QueueMode(0);
        if (_activated && _printed.SharedInstruction is { GrantsChosenProtection: true })
            _game.Script(_you).QueueChoice(options =>
            {
                _protectionsOffered = options.Count;
                return [.. options.Where(option => option.ToString() == "Red")];
            });
        _sourceZone = _source.Zone;
        if (_taps.Length > 0 && _activated)
        {
            var offered = _game.Script(_you).TargetRequestsSeen[^1].LegalCandidates;
            offered.Should().Contain(_taps[^1], _line);
            if (_printed.Taps!.Other) offered.Should().NotContain(_source, _line);
        }

        if (_chosen is not null && _activated)
        {
            var offered = _game.Script(_you).TargetRequestsSeen[^1].LegalCandidates;
            offered.Should().Contain(_chosen, _line);
            if (_secondReturn is not null)
            {
                offered.Should().Contain(_secondReturn, _line);
                var request = _game.Script(_you).TargetRequestsSeen[^1];
                (request.MinTargets, request.MaxTargets).Should().Be((0, 2), _line);
            }
            if (_decoy is not null) offered.Should().NotContain(_decoy, _line);
            if (_printed.Returns?.Another == true || _printed.Copies?.Another == true) offered.Should().NotContain(_source, _line);
        }

        return _activated;

        bool IsOffered() => OfferedPriorityActions.For(_game.Context(_you), _game.Services.Effects)
            .OfType<PriorityAction.ActivateAbility>().Any(action => ReferenceEquals(action.Ability, ability));
    }

    private Action<int> WatchGroupSize(string words)
    {
        var friend = (Permanent)_game.Place(_you, "Hill Giant");
        var foe = (Permanent)_game.Place(InstructionGame.Opponent(_game, _you), "Grizzly Bears");
        var sourceSize = InstructionGame.WatchBaseSize(_source, words, AnnouncedX);
        var friendSize = InstructionGame.WatchBaseSize(friend, words, AnnouncedX);
        var spared = InstructionGame.WatchBaseSize(foe, words);
        return times =>
        {
            // CR 109.5: the activating player still controls the ability if the source changes hands.
            sourceSize(ReferenceEquals(_source.Controller, _you) ? times : 0);
            friendSize(times);
            spared(0);
        };
    }

    /// <summary>Costs are paid and nothing has happened yet (CR 601.2h, 602.2b).</summary>
    internal void CheckPaid()
    {
        if (_blighted is { } blighted)
            blighted.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(_printed.Blight, _line);
        _activated.Should().BeTrue(_line);
        if (_printed.SacrificesSource) _source.Zone.Should().NotBe(ZoneType.Battlefield);
        else _source.IsTapped.Should().Be(_printed.TapsSource || _printed.SharedInstruction?.UntapsSource == true);
        if (_printed.Noun is not null)
        {
            _fodder[0].Zone.Should().NotBe(ZoneType.Battlefield, "the chosen permanent is sacrificed as the cost");
            _fodder[1].Zone.Should().Be(ZoneType.Battlefield);
        }

        if (_picked.Count > 0) _picked.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard, _line);
        CheckChosen();
        _you.ManaPool.Total.Should().Be(0);
        foreach (var seat in _game.Players)
        {
            (seat.LifeTotal, seat.Zones.Hand.Count).Should().Be(
                (_before[seat].Life - (ReferenceEquals(seat, _you) ? _printed.LifePaid : 0), _before[seat].Hand + HandFromCosts(seat)),
                "nothing has resolved");
            seat.Zones.Library.GetCards().Should().Equal(_libraries[seat], "nothing has resolved");
        }
    }

    internal async Task PlayAsync()
    {
        if (Ability() is not { } ability) return;
        if (await ActivateAsync(ability)) await _game.ResolveAsync();
    }

    /// <summary>What the printed words say the activation did, to every seat.</summary>
    internal void Check(int? draws = null, int? life = null, int? seen = null, bool exiled = false, bool redirected = false,
        ZoneType returnedTo = ZoneType.Hand, int tokens = 1, int lossMultiplier = 1)
    {
        _activated.Should().BeTrue(_line);
        _sorcery.Should().Be(_printed.SorcerySpeed);
        if (_printed.SharedInstruction is { GrantsChosenProtection: true } granted)
            _protectionsOffered.Should().Be(granted.ProtectionChoices, _line);
        _usedUp.Should().Be(_printed.OnceEachTurn, "the turn's one use is spent only where the words limit it (CR 602.5b)");
        // The mana is in the pool already: only {T} and a tap cost tap anything.
        _tapped.Should().BeEquivalentTo(ExpectedTaps());
        // Only the look-assignments proof has the replacement in play before the price is paid.
        if (_printed.Chosen?.Kind != "tap") CheckChosen(redirected && _assignments is not null);
        CheckTaps();
        CheckReturnPayment(sourceLeft: false);
        _you.ManaPool.Total.Should().Be(0);
        if (_printed.SacrificesSource)
            _source.Ref.Should().NotBe(_sourceBeforePayment, "the sacrificed object is gone, even if another incarnation returns (CR 400.7)");
        else if (!_sourceLeaves && _source.IsPresentOnBattlefield && _printed.SharedInstruction?.UntapsSource != true)
            _source.IsTapped.Should().Be(_printed.TapsSource);
        if (_checkSearchOrPlay is { } check)
        {
            check();
            return;
        }
        CheckGroup(redirected);
        if (_printed.Noun is not null)
        {
            _fodder[0].Zone.Should().NotBe(ZoneType.Battlefield);
            _fodder[1].Zone.Should().Be(ZoneType.Battlefield, "one permanent is sacrificed");
            _offered.Should().Contain(_fodder[1]);
            if (_printed.Another) _offered.Should().NotContain(_source);
        }

        foreach (var seat in _game.Players)
        {
            var (before, after) = (_before[seat], Look(seat));
            var yours = ReferenceEquals(seat, _you);
            var action = _printed.SharedInstruction?.Keyword;
            var drawn = yours || _printed.EachPlayerDraws ? (draws ?? _printed.Draws) + (action?.Game.HandCards(action.Count, _libraries[seat]) ?? 0) : 0;
            if (_observeInstruction is null || _printed.AttachedOperation is not null)
                after.Life.Should().Be(before.Life + LifeChange(seat, life, lossMultiplier),
                    $"the life of {seat.Name}");
            var afterOtherEffects = before.Hand + HandFromCosts(seat) + drawn + (returnedTo == ZoneType.Hand ? Returned(seat) : 0)
                    + (yours && _returnPayment is not null ? 1 : 0)
                    + (yours && !redirected && _printed.Graveyard?.To == "to your hand" ? _picked.Count : 0)
                    + (yours && _commander is not null && _printed.CommanderDestination == ZoneType.Hand && !redirected ? 1 : 0)
                    + (yours && _search is { GoesToHand: true } search ? search.Count : 0)
                    + (yours ? _topTake?.KeptCount ?? 0 : 0)
                    + (yours ? _assignments?.CardsToHand ?? 0 : 0)
                    - (yours && _held is not null ? 1 : 0);
            var discarded = _printed.SharedInstruction?.Discarding is { } discard
                && discard.Names(seat, _you, _instructionTarget as Player) ? Math.Min(afterOtherEffects, discard.Count) : 0;
            if (!yours || _printed.SharedInstruction?.MillPick != true)
                after.Hand.Should().Be(afterOtherEffects - discarded, $"the hand of {seat.Name}");
        }

        _topTake?.Check();
        _assignments?.Check();
        _observeInstruction?.Invoke(1);
        _observeAttachedHost?.Invoke(1, false);
        CheckLibraries(draws ?? _printed.Draws, seen, exiled, redirected);
        CheckReturned(returnedTo, sourceLeft: false);
        CheckFromHand(redirected);
        CheckCommanderMove(redirected);
        CheckCopy(sourceLeft: false);
        CheckTokens(tokens);
        CheckNextCastRegistration();
        CheckFighters(redirected);
    }

    // CR 701.26a, 502.3: the chosen permanents are tapped or untapped, or held for their controller's next untap step.
    private void CheckTaps(bool sourceLeft = false)
    {
        if (_printed.PhasesOut)
        {
            if (_phasingHost is { } host)
            {
                host.IsPhasedOut.Should().BeTrue(_line);
                _source.IsPhasedOut.Should().Be(!sourceLeft, _line);
            }
            else if (_printed.Taps is not { } picks)
                _source.IsPhasedOut.Should().Be(!sourceLeft, _line);
            else
                for (var i = 0; i < _taps.Length; i++) _taps[i].IsPhasedOut.Should().Be(i < picks.Count, _line);
            return;
        }
        if (_printed.Taps is not { } words) return;
        if (!_printed.Holds)
        {
            words.Check(_taps, words.Count);
            return;
        }

        for (var i = 0; i < _taps.Length; i++)
        {
            UntapStepRestrictions.ShouldSkipUntap(_taps[i], _taps[i].Controller!).Should().Be(i < words.Count, _line);
            _taps[i].IsTapped.Should().BeFalse(_line);
        }
    }

    // CR 608.2d, 110.5b: the chosen card is on the battlefield under its controller, and no other card of a hand moved.
    private void CheckFromHand(bool redirected)
    {
        if (_held is null) return;
        _held.Zone.Should().Be(redirected ? ZoneType.Exile : ZoneType.Battlefield, _line);
        if (CountsLandsForEntry)
            ((Permanent)_held).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(redirected ? 0 : 2, _line);
        if (!redirected)
        {
            _held.Should().BeAssignableTo<Permanent>().Which.Controller.Should().BeSameAs(_you, _line);
            ((Permanent)_held).IsTapped.Should().Be(_printed.FromHand!.Value.Tapped, _line);
        }

        _kept.Should().OnlyContain(card => card.Zone == ZoneType.Hand, _line);
    }

    internal int ReturnMoveCount =>
        (_printed.Returns is not null && _chosen is not null ? 1 : 0)
        + (_secondReturn is not null ? 1 : 0)
        + (_printed.ReturnsSelf && !ReferenceEquals(_chosen, _source) ? 1 : 0);

    // The cards this seat's hand gains: the chosen permanent or the source, when the seat owns it. A token in a hand ceases
    // to exist (CR 111.7, 704.5d).
    private int Returned(Player seat) =>
        (_printed.Returns is not null && _chosen is { IsToken: false } && ReferenceEquals(_chosen.Owner, seat) ? 1 : 0)
        + (_secondReturn is { IsToken: false } && ReferenceEquals(_secondReturn.Owner, seat) ? 1 : 0)
        + (_printed.ReturnsSelf && !_sourceWasToken && ReferenceEquals(_source.Owner, seat) ? 1 : 0)
        + (_activationHost is { } host && _printed.AttachedOperation is { } attached
            ? AttachedHostObservations.AddsToHand(attached.Action, seat, host, _source) : 0);

    private void CheckReturned(ZoneType to, bool sourceLeft)
    {
        if (_printed.Returns is not null && _chosen is { } chosen)
        {
            if (!chosen.IsToken) chosen.Zone.Should().Be(to, $"{_line}: the chosen permanent (CR 400.3)");
            else chosen.Zone.Should().NotBe(ZoneType.Battlefield, _line);
            _secondReturn?.Zone.Should().Be(to, _line);
            _decoy?.Zone.Should().Be(ZoneType.Battlefield, "only the chosen one");
        }

        if (_printed.ReturnsSelf && !_sourceWasToken && !sourceLeft) _source.Zone.Should().Be(to, _line);
    }

    /// <summary>Each seat's library and where its top cards went: a draw to the hand, a scried card to the bottom, a surveilled
    /// or milled card to the graveyard, and nothing at another seat.</summary>
    private void CheckLibraries(int draws, int? seen = null, bool exiled = false, bool redirected = false)
    {
        if (_topTake is not null || _topOrder is not null || _assignments is not null) return;
        if ((_observeInstruction is not null && (_printed.SharedInstruction?.LibraryMove is not null || _printed.SharedInstruction?.MillPick == true))
            || (_observeAttachedHost is not null && _printed.AttachedOperation?.Action is AttachedHostObservation.Shuffle or AttachedHostObservation.Third))
            return;
        if (_printed.Graveyard is { } graveyard)
        {
            var zone = graveyard.To switch
            {
                "to your hand" => ZoneType.Hand,
                "to the battlefield" or "to the battlefield tapped" => ZoneType.Battlefield,
                _ => ZoneType.Library,
            };
            foreach (var card in _picked)
            {
                card.Zone.Should().Be(redirected ? ZoneType.Exile : zone, _line);
                if (!redirected && zone == ZoneType.Battlefield)
                {
                    var permanent = (Permanent)card;
                    permanent.Controller.Should().BeSameAs(_you);
                    permanent.IsTapped.Should().Be(graveyard.To == "to the battlefield tapped");
                }
            }
            _others.Should().OnlyContain(card => card.Zone == ZoneType.Graveyard, _line);
        }
        foreach (var seat in _game.Players)
        {
            var yours = ReferenceEquals(seat, _you);
            var before = _libraries[seat];
            if (yours && _search is not null)
            {
                seat.Zones.Library.GetCards().Select(card => card.InstanceId)
                    .Should().BeEquivalentTo(before.Except(_searchWitnesses).Select(card => card.InstanceId), _line);
                continue;
            }
            var scried = yours && _printed.Scry > 0 ? Math.Min(seen ?? _printed.Scry, before.Length) : 0;
            var surveilled = yours && _printed.Surveil > 0 ? Math.Min(seen ?? _printed.Surveil, before.Length) : 0;
            var milled = MillInstructionGame.ActivationCount(_printed, seat, _you, _instructionTarget as Player, before.Length);
            var instructionCards = ReferenceEquals(seat, _instructionPlayer ?? _you)
                && _printed.SharedInstruction?.Keyword is { } action ? action.Game.LibraryCards(action.Count, before) : 0;
            var drawn = Math.Min((yours || _printed.EachPlayerDraws ? draws : 0) + instructionCards, before.Length);
            var gone = drawn + surveilled + milled;
            var expected = before.Skip(gone + scried).Concat(before.Skip(gone).Take(scried));
            if (yours && !redirected && _printed.Graveyard is { } returning)
            {
                if (returning.To == "on top of your library") expected = _picked.Cast<ICard>().Concat(expected);
                if (returning.To == "on the bottom of your library") expected = expected.Concat(_picked);
            }
            seat.Zones.Library.GetCards().Should().Equal(expected, $"the library of {seat.Name}");
            foreach (var card in before.Skip(drawn).Take(surveilled + milled))
                card.Zone.Should().Be(exiled ? ZoneType.Exile : ZoneType.Graveyard, $"a card of {seat.Name} left their library");
        }
    }

    internal void ObserveGroupDamageNow()
    {
        if (_printed.SharedInstruction is not { } instruction || FixedGroupDamageWords.Read(instruction.Words) is not { } group)
            return;
        var dealer = Majik.Core.Effects.DamageSourceInfo.Of(_source, _sourceBeforePayment);
        // CR 107.3a: an X in the words is the announced one.
        _observeInstruction = (group with { Amount = group.Amount == 0 ? AnnouncedX : group.Amount })
            .Watch(_game, _you, _source, dealer);
    }

    internal void SourceChangedController(Player controller)
    {
        if (_printed.SharedInstruction?.Keyword is not { Target: null, Game.UsesSubjectsController: true } action) return;
        _instructionPlayer = controller;
        action.Arrange(_game, controller);
        _libraries[controller] = controller.Zones.Library.GetCards().ToArray();
        _observeInstruction = action.Watch(_game, controller, _source, chosen: null);
    }

    /// <summary>The instruction happened for the players the words name, and for no one else.</summary>
    internal void CheckResolved(bool sourceLeft = false)
    {
        // A source that has left is not the object the words name (CR 400.7), and its chosen target is returned anyway
        // (CR 113.7a).
        CheckReturned(ZoneType.Hand, sourceLeft);
        CheckCopy(sourceLeft);
        CheckFromHand(redirected: false);
        CheckCommanderMove(redirected: false);
        CheckTokens();
        CheckNextCastRegistration();
        CheckFighters();
        CheckTaps(sourceLeft);
        CheckReturnPayment(sourceLeft);
        if (_printed.ReturnsSelf && sourceLeft && _sourceZone == ZoneType.Battlefield)
            _source.Zone.Should().Be(ZoneType.Graveyard, _line);
        if (_observeInstruction is null || _printed.AttachedOperation is not null)
            foreach (var seat in _game.Players)
                seat.LifeTotal.Should().Be(_before[seat].Life + LifeChange(seat),
                    $"the life of {seat.Name}");
        if (_observeInstruction is not null)
        {
            // CR 400.7: an instruction about the source finds nothing once the source has left.
            var sourceNoLongerExists = sourceLeft && (_printed.SharedInstruction?.LibraryMove is { HasTarget: false }
                || _printed.SharedInstruction is { AddsABlock: true } or { AttachmentTarget: not null });
            _observeInstruction(sourceNoLongerExists ? 0 : 1);
        }
        _observeAttachedHost?.Invoke(1, sourceLeft);
        if (_checkSearchOrPlay is { } check)
        {
            check();
            return;
        }
        CheckLibraries(_printed.Draws);
        // A source moved by the test itself is not the words' doing.
        _sourceLeaves = false;
        CheckGroup(redirected: false);
    }

    private void CheckReturnPayment(bool sourceLeft)
    {
        if (_returnPayment is null) return;
        _returnPayment.Zone.Should().Be(ZoneType.Hand, _line);
        if (_source.IsPresentOnBattlefield)
            CombatAbilities.HasKeyword(_source, "Indestructible").Should().Be(!sourceLeft, _line);
    }

    private void CheckCommanderMove(bool redirected)
    {
        if (_commander is not null && _printed.CommanderDestination is { } destination)
            _commander.Zone.Should().Be(redirected ? ZoneType.Exile : destination, _line);
    }

    private void CheckNextCastRegistration()
    {
        if (_printed.CopiesNextCast)
            _game.Services.Triggers.WaitingOrDelayed
                .Where(trigger => trigger is DelayedTriggeredAbility { Program: TriggerProgram.NextInstantOrSorceryCopyProgram }
                    && ReferenceEquals(trigger.Controller, _you))
                .Should().ContainSingle();
    }

    private static Seen Look(Player seat) => new(seat.LifeTotal, seat.Zones.Hand.Count, seat.Zones.Library.Count,
        seat.Zones.Graveyard.Count, seat.Zones.Battlefield.Count, seat.Zones.Exile.Count);
}
