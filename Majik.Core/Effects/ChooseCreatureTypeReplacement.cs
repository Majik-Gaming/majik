using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// #4142 — the creature type chosen for one permanent "as it enters" (CR 614.12,
/// 205.3m). It is the permanent object's (<see cref="ChoiceSlots"/>): a card that
/// leaves and comes back is a new object (CR 400.7) and chooses again.
/// </summary>
public sealed class CreatureTypeChoice
{
    private readonly Card _card;

    public CreatureTypeChoice(ICard card) => _card = (Card)(card ?? throw new ArgumentNullException(nameof(card)));

    /// <summary>The chosen type's printed name ("Elf", "Assembly-Worker"), or
    /// null: none chosen for the object on the battlefield now.</summary>
    public string? Chosen => CreatureTypes.ChosenFor(_card);

    /// <summary>The chosen type as a <see cref="CardSubtype"/>, or null when
    /// none is chosen or the type has no enum value yet (#4128: those types
    /// are dropped from the cards that print them, so nothing has them).</summary>
    public CardSubtype? Subtype => Chosen is { } name ? CreatureTypes.ToSubtype(name) : null;

    /// <summary>Record <paramref name="name"/> for the object now entering
    /// (asked by the entering replacement, before or as the move commits).</summary>
    public void Choose(string name) => Choose(name, CopyGifts.CurrentStamp(_card));

    internal void Choose(string name, Layers.Timestamp copyEffect)
    {
        var choice = _card.ChoicesToWrite;
        choice.CreatureType = name;
        choice.CreatureTypeCopyEffect = copyEffect;
    }

    /// <summary>The entering object gets no type (it could not be asked).</summary>
    public void Clear()
    {
        if (_card.ChoicesMade is { } made) made.CreatureType = null;
    }

    /// <summary>
    /// #4160 — "As this enters, choose a creature type" for a card built for a
    /// game: registers the <see cref="ChooseCreatureTypeReplacement"/> that asks
    /// the entering permanent's controller (CR 614.12) and returns the choice the
    /// card's abilities read (through <see cref="CardBuildContext.WhileOnBattlefield"/>,
    /// or lazily in a mana ability's spend restriction).
    /// </summary>
    /// <param name="againstOpponents">The chosen type is hurt (Plague Engineer):
    /// the bot ranks the opponents' types first.</param>
    /// <param name="asItEnters">What else happens to the entering permanent
    /// because of the choice (Banner of Kinship's fellowship counters, CR
    /// 614.1c): given the move, the chosen type and the chooser.</param>
    public static CreatureTypeChoice AskAsItEnters(CardBuildContext ctx, ICard card, bool againstOpponents = false,
        Func<ZoneMoveIntent, string, Player, ZoneMoveIntent>? asItEnters = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(card);
        var s = ctx.Services;
        var choice = new CreatureTypeChoice(card);
        s.Replacements.Register(new ChooseCreatureTypeReplacement(card, choice, s.Players, againstOpponents, s.Zones, asItEnters));
        return choice;
    }
}

/// <summary>
/// #4142 — one creature type offered on the "choose a creature type" prompt.
/// <see cref="ToString"/> is the option's label: the type's name, marked with
/// <see cref="NoCardMarker"/> when no card in the engine carries the type yet
/// (#4128: <see cref="CardSubtype"/> has no value for it), so choosing it is
/// legal (CR 205.3m) but matches nothing.
/// </summary>
public sealed record CreatureTypeOption(string Name)
{
    public const string NoCardMarker = " *";

    public bool CarriedByCards => CreatureTypes.ToSubtype(Name) is not null;

    public override string ToString() => CarriedByCards ? Name : Name + NoCardMarker;
}

/// <summary>
/// #4142 — every creature type a player may choose (CR 205.3m), and how a
/// chosen name is matched against a permanent.
/// </summary>
public static class CreatureTypes
{
    /// <summary>The type chosen for <paramref name="card"/> as it entered, or
    /// null when it chooses none or has not chosen yet (what a client shows on
    /// the permanent).</summary>
    public static string? ChosenFor(ICard card) =>
        card is Card { Zone: ZoneType.Battlefield } permanent ? permanent.ChoicesMade?.CreatureType : null;

    // CR 607.5a. Keep the original choice visible, but do not give it to an ability acquired later.
    internal static CardSubtype? CurrentSubtypeFor(ICard card) =>
        card is Card { IsPresentOnBattlefield: true } permanent ? WrittenOn(permanent) : null;

    internal static string? LinkedName(Card card) =>
        card.ChoicesMade is { CreatureType: { } name } choice && choice.CreatureTypeCopyEffect == CopyGifts.CurrentStamp(card)
            ? name : null;

    /// <summary>#4160 — <see cref="ChosenFor"/> as a <see cref="CardSubtype"/>,
    /// or null (none chosen, or a type with no enum value, #4128).</summary>
    public static CardSubtype? ChosenSubtypeFor(ICard card) =>
        ChosenFor(card) is { } name ? ToSubtype(name) : null;

    /// <summary>CR 205.3m, 614.12 — whether <paramref name="card"/> is of the
    /// creature type chosen as <paramref name="source"/> entered: a spend
    /// restriction's "of the chosen type". While no type is chosen for the
    /// source (it was not asked), the restriction keeps the rest of its words and
    /// no type refinement; a chosen type with no enum value (#4128) matches
    /// nothing.</summary>
    public static bool IsOfChosenType(ICard card, ICard source)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(source);
        if (ChosenFor(source) is not { } name) return true;
        return ToSubtype(name) is { } subtype && CurrentCharacteristics.HasSubtype(card, subtype);
    }

    /// <summary>CR 205.3m, 702.73a — whether the two objects share a creature type, as each has them now: a
    /// changeling has every creature type, in every zone. The one reading of "shares a creature type with".</summary>
    public static bool Share(ICard first, ICard second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        foreach (var subtype in CurrentCharacteristics.Subtypes(first))
            if (IsCreatureType(subtype) && CurrentCharacteristics.HasSubtype(second, subtype)) return true;
        return false;
    }

    /// <summary>The type written on the object <paramref name="card"/> is,
    /// entering or on the battlefield, as a <see cref="CardSubtype"/>.</summary>
    internal static CardSubtype? WrittenOn(Card card) =>
        LinkedName(card) is { } name ? ToSubtype(name) : null;

    /// <summary>CR 614.12, 607.5a — a direct choice belongs to the current set of abilities.</summary>
    internal static void Write(Card card, CardSubtype chosen) =>
        new CreatureTypeChoice(card).Choose(chosen.ToString());

    /// <summary>The creature types written with a space (CR 205.3m: "Time
    /// Lord"); every other subtype is one word.</summary>
    private static readonly string[] MultiWord = [SubtypeNames.Printed(CardSubtype.TimeLord)];

    internal static IEnumerable<string> Subtypes(string afterDash)
    {
        var rest = afterDash.Trim();
        foreach (var m in MultiWord)
        {
            if (!rest.Contains(m, StringComparison.Ordinal)) continue;
            yield return m;
            rest = rest.Replace(m, " ", StringComparison.Ordinal);
        }
        foreach (var w in rest.Split(' ', StringSplitOptions.RemoveEmptyEntries)) yield return w;
    }

    /// <summary>All creature types for changeling, type removal and animations (CR 205.3m, 702.73a).</summary>
    public static IReadOnlyList<CardSubtype> AllSubtypes { get; } = SubtypeClasses.CreaturesByName;

    /// <summary>All legal choices, including token-only types (CR 205.3m).</summary>
    public static IReadOnlyList<string> All { get; } = AllSubtypes.Select(SubtypeNames.Printed).ToImmutableArray();

    public static bool IsCreatureType(CardSubtype st) => SubtypeClasses.Creatures.Contains(st);

    // CR 205.3: a subtype in common must belong to the creature subtype list.
    internal static bool Share(IReadOnlySet<CardSubtype> first, IReadOnlySet<CardSubtype> second)
    {
        if (first.Count > second.Count) (first, second) = (second, first);
        foreach (var subtype in first)
            if (IsCreatureType(subtype) && second.Contains(subtype)) return true;
        return false;
    }

    public static bool IsClassified(CardSubtype st) => SubtypeClasses.IsPermanentSubtype(st)
        || SubtypeClasses.Spells.Contains(st) || SubtypeClasses.IsLegacy(st);

    /// <summary>The <see cref="CardSubtype"/> for a creature type's printed name,
    /// or null when the enum has none (#4128).</summary>
    public static CardSubtype? ToSubtype(string name)
    {
        return SubtypeNames.TryParse(name, out var st) ? st : null;
    }

    /// <summary>
    /// The types to list first for <paramref name="chooser"/>: for a choice that
    /// hurts (Plague Engineer), the types most common among the opponents'
    /// creatures on the battlefield; otherwise the types most common among the
    /// chooser's own creature cards (battlefield, hand, library, graveyard: the
    /// deck, which its player knows). The bot takes
    /// the first; a person sees them at the top of the list.
    /// </summary>
    public static IReadOnlyList<string> Ranked(Player chooser, IReadOnlyList<Player> players, bool againstOpponents)
    {
        IEnumerable<ICard> pool = againstOpponents
            ? ContextOpponents.Of(players, chooser).SelectMany(p => p.Zones.Battlefield.GetCards())
            // The chooser's own deck: what they control and every card of
            // theirs in hand, library and graveyard. A player knows their own
            // decklist, so the library's contents (never its order) are fair
            // to count; a turn-one Cavern of Souls names the deck's type even
            // before a creature is drawn.
            : chooser.Zones.Battlefield.GetCards().Concat(chooser.Zones.Hand.GetCards())
                .Concat(chooser.Zones.Library.GetCards()).Concat(chooser.Zones.Graveyard.GetCards());
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var c in pool.Where(c => CurrentCharacteristics.HasType(c, CardType.Creature)))
            foreach (var name in All)
                if (ToSubtype(name) is { } st && CurrentCharacteristics.HasSubtype(c, st))
                    counts[name] = counts.GetValueOrDefault(name) + 1;
        var top = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key).ToList();
        return top.Concat(All.Where(n => !counts.ContainsKey(n))).ToList();
    }
}

/// <summary>
/// #4142 / CR 614.12 — "As this enters, choose a creature type." Watches the
/// permanent's own move onto the battlefield and, on the async path, asks its
/// controller through <see cref="IPlayerAgent.ChooseAsync"/> (a pick-one over
/// every creature type, <see cref="CreatureTypes.All"/>), then records the
/// pick on the permanent's <see cref="CreatureTypeChoice"/>. The move itself is
/// not changed. The factory reads the choice when the permanent's static
/// abilities register (<see cref="CardBuildContext.WhileOnBattlefield"/>).
/// </summary>
public sealed class ChooseCreatureTypeReplacement : IReplacementEffect<ZoneMoveIntent>
{
    private readonly ICard _card;
    private readonly CreatureTypeChoice _choice;
    private readonly Func<IReadOnlyList<Player>> _players;
    private readonly bool _againstOpponents;
    private readonly ZoneService? _zones;
    private readonly Func<ZoneMoveIntent, string, Player, ZoneMoveIntent>? _asItEnters;
    private Layers.Timestamp _copyEffect;

    /// <param name="againstOpponents">True when the chosen type is hurt (Plague
    /// Engineer): the bot ranks the opponents' types first.</param>
    /// <param name="zones">Where a move that could not ask is reported
    /// (ZoneService.ChoiceReplacementSkipped).</param>
    public ChooseCreatureTypeReplacement(ICard card, CreatureTypeChoice choice, Func<IReadOnlyList<Player>> players,
        bool againstOpponents, ZoneService? zones = null,
        Func<ZoneMoveIntent, string, Player, ZoneMoveIntent>? asItEnters = null)
    {
        _card = card ?? throw new ArgumentNullException(nameof(card));
        _choice = choice ?? throw new ArgumentNullException(nameof(choice));
        _players = players ?? throw new ArgumentNullException(nameof(players));
        _againstOpponents = againstOpponents;
        _zones = zones;
        _asItEnters = asItEnters;
    }

    public ICard EntryAbilitySource => _card;
    public bool OneShot => false;
    public object? Tag => this;
    public bool RequiresChoice => true;

    internal ReplacementBus? SynchronousChoices { get; init; }
    internal bool RankPublicTypes { get; init; }
    internal bool HurtsOwnCreatures { get; init; }
    public bool AsksOnEveryPath => SynchronousChoices is not null;

    internal void StampCopy(Layers.Timestamp copyEffect) => _copyEffect = copyEffect;

    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        ReferenceEquals(intent.Card, _card)
        && intent.ToZone == ZoneType.Battlefield
        && intent.FromZone != ZoneType.Battlefield;

    /// <summary>No context to ask on: nothing is chosen for anyone (a person's
    /// choice is never made for them), so the permanent has no type, and the
    /// move is reported like a direct add that skipped the choice (#3929).
    /// A move that skips this replacement altogether also leaves no type:
    /// <see cref="CreatureTypeChoice.Chosen"/> belongs to one object.</summary>
    public ZoneMoveIntent? Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
    {
        _choice.Clear();
        if (SynchronousChoices?.AskNow is not { } askNow || (intent.Controller ?? _card.Owner) is not { } chooser
            || PlayerDecisions.Of(chooser) is not { } decisions || !decisions.IsSeated(chooser))
        {
            _zones?.ReportChoiceSkipped(_card, this);
            return intent;
        }

        askNow(async ct =>
        {
            intent = await ChooseAsync(intent, chooser, decisions, view: null, ct).ConfigureAwait(false);
            return true;
        });
        return intent;
    }

    public async ValueTask<ZoneMoveIntent?> ReplaceAsync(ZoneMoveIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
    {
        _choice.Clear();
        var chooser = intent.Controller ?? _card.Owner;
        // The entering permanent's controller chooses (CR 614.12), even when
        // the move resolves in another player's context (#4195).
        var decisions = chooser is null ? null : ctx.DecisionsOf(chooser);
        if (chooser is null || decisions is null)
        {
            _zones?.ReportChoiceSkipped(_card, this);
            return intent;
        }

        return await ChooseAsync(intent, chooser, decisions, ctx.Game, ctx.Ct).ConfigureAwait(false);
    }

    private async ValueTask<ZoneMoveIntent> ChooseAsync(ZoneMoveIntent intent, Player chooser, IDecisions decisions,
        Game.GameContext? view, CancellationToken ct)
    {
        var ranked = RankPublicTypes
            ? StaticTypeChoicePolicy.Ranked(chooser, _players(), _againstOpponents, HurtsOwnCreatures)
            : CreatureTypes.Ranked(chooser, _players(), _againstOpponents);
        var req = new ChoiceRequest(
            ChoiceKind.PickOne,
            $"{_card.Name}: choose a creature type",
            Min: 1, Max: 1,
            Candidates: ranked.Select(n => (object)new CreatureTypeOption(n)).ToList(),
            Intent: _againstOpponents ? BotIntent.Removal : BotIntent.Buff);
        var picked = await decisions.Ask(
            DeclarativeChoice.Of(chooser, view, req), ct).ConfigureAwait(false);
        var type = ((CreatureTypeOption)picked[0]).Name;
        _choice.Choose(type, _copyEffect);
        // CR 614.12, 614.1c — what the choice decides about the entry itself
        // (counters it enters with) is applied to the same move.
        if (_asItEnters is not null) intent = _asItEnters(intent, type, chooser);
        return intent;
    }
}
