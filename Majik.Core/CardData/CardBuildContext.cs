using Majik.Core.Abilities;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData;

/// <summary>
/// What a factory receives when a live game builds its card: the owner, the
/// card's data row (null when the repository does not know the name) and the
/// game's <see cref="GameServices"/>. A factory opts in by declaring
/// <c>public static &lt;Card&gt; Create(CardBuildContext ctx)</c>; the
/// generated dispatcher then calls it for every card type, lands included
/// (#3654 stage 1). The factory is authoritative for that card: it registers
/// its own triggers, replacements and continuous effects on these services.
/// </summary>
///
/// <para><b>Lifetime rule.</b> What a context-built card puts into the game's
/// services, and when it comes out again:</para>
/// <list type="bullet">
/// <item><b>When the card is built:</b> only what modifies how the card itself
/// enters the battlefield (CR 614.1c-d, 614.12: "enters tapped", "enters with
/// counters"). It applies to that card's own entering and to nothing else, so
/// it stays for the game. The card's triggered abilities go on the card; the
/// TriggerManager binds them by zone (CR 603.6).</item>
/// <item><b>While it is on the battlefield:</b> everything else: the
/// continuous effects of its static abilities (CR 611.3a), replacement effects
/// that apply while it is in play, rules restrictions. These go through
/// <see cref="WhileOnBattlefield"/>, which the card itself runs from its zone:
/// made as it enters, undone as it leaves for any zone (graveyard, exile,
/// hand, library, stack), whatever moved it. Back on the battlefield it is a
/// new object (CR 400.7) and registers afresh.</item>
/// <item><b>On being turned face down</b> (CR 708.2, 708.2a) the permanent has no
/// abilities of its own, so every one of these registrations is undone, and made again
/// as it is turned face up (CR 708.8): a face-down permanent holds in the game only what
/// other objects gave it. This is the same lifetime, not another mechanism, and a factory
/// need not know of it.</item>
/// <item><b>On a control change</b> (CR 108.4, 110.2) the battlefield
/// registrations are undone and redone, so one that reads the permanent's
/// controller (Teferi's "each opponent") follows the new controller.</item>
/// <item><b>Whose each registration is</b> (CR 400.2, 603.6, 614.1c–d, 614.12, 708.2a): what a card registers as
/// it is built, from a hand or a library, is that card's, and the buses say so
/// (<see cref="ReplacementBus.MadeFor"/>, <see cref="Majik.Core.Events.EventBus.MadeFor"/>), recorded once for every
/// build path by <see cref="BuildOrigin"/>, never by a factory. A rule of the game that a card only introduces
/// (finality counters, CR 122.1h) is the game's: it is registered with
/// <see cref="ReplacementBus.RegisterForTheGame{TIntent}"/> and has no card. A copy of the game keeps the record
/// bound to the copy's cards, so a copy made for one seat can leave out what a card hidden from that seat
/// registered. What a resolution registers (CR 611.2) has no card. A permanent that becomes a copy of another
/// card (CR 707.2) is given that card's registrations as its own.</item>
/// <item><b>Phasing</b> (CR 702.26d) is not implemented by the engine; when it
/// is, phasing out must undo the battlefield registrations like leaving.</item>
/// </list>
/// <para>The guard test (CardBuildContextGuardTests) builds every migrated
/// card, moves it onto the battlefield and off it to each other zone, and
/// requires every service to be back at its pre-entry registrations; BuildOriginGuardTests
/// builds every implemented card and requires each registration to name it.</para>
/// </summary>
public sealed record CardBuildContext(Player Owner, CardEntity? Entity, GameServices Services)
{
    /// <summary>The printed name the card is being built as (a reprint or
    /// cycle factory serves several names).</summary>
    public string? Name => Entity?.Name;

    /// <summary>
    /// Register something only while <paramref name="card"/> is on the
    /// battlefield. <paramref name="register"/> makes the registration and
    /// returns the action that undoes it; the card runs both from its zone
    /// and controller changes (see the lifetime rule above).
    /// </summary>
    public void WhileOnBattlefield(Majik.Core.Cards.ICard card, Func<Action> register)
    {
        ArgumentNullException.ThrowIfNull(card);
        ((Majik.Core.Cards.Card)card).AddBattlefieldRegistration(register);
    }

    /// <summary>
    /// The continuous effect of a static ability of <paramref name="card"/>
    /// (CR 611.3a): made as the card enters the battlefield, with its timestamp
    /// then (CR 613.7d), and gone as it leaves.
    /// </summary>
    public void ContinuousEffectWhileOnBattlefield(Majik.Core.Cards.ICard card, Func<ContinuousEffect> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var effects = Services.Effects;
        WhileOnBattlefield(card, () =>
        {
            var effect = build();
            effects.Register(effect);
            return () => effects.Unregister(effect);
        });
    }

    /// <summary><see cref="ContinuousEffectWhileOnBattlefield(Majik.Core.Cards.ICard, Func{ContinuousEffect})"/>
    /// for a <c>static</c> function, which is handed the card.</summary>
    public void ContinuousEffectWhileOnBattlefield(Majik.Core.Cards.Permanent card, Func<Majik.Core.Cards.Permanent, ContinuousEffect> build) =>
        WhileOnBattlefield(card, BattlefieldRegistrations.Effect(card, Services.Effects, build));

    /// <summary>CR 611.3a — a static combat restriction whose selector and battlefield
    /// registration follow the source into a simulated game.</summary>
    public void ContinuousEffectWhileOnBattlefield(Majik.Core.Cards.Permanent card, CombatRestriction restriction, Selector which)
    {
        ArgumentNullException.ThrowIfNull(card);
        RuleEffects.ValidateStaticSelector(which);
        _ = RuleEffects.ChangeFor(restriction);
        card.AddBattlefieldRegistration(BattlefieldRegistrations.Effect(card, Services.Effects, restriction, which));
    }

    /// <summary><see cref="WhileOnBattlefield(Majik.Core.Cards.ICard, Func{Action})"/>
    /// for a <c>static</c> function, which is handed the card and the game's services.</summary>
    public void WhileOnBattlefield(Majik.Core.Cards.Permanent card, Func<Majik.Core.Cards.Permanent, GameServices, Action> register) =>
        WhileOnBattlefield(card, BattlefieldRegistrations.Of(card, Services, register));

    /// <summary>
    /// A fact about the turn that a card's text asks for ("if you attacked this
    /// turn"): it holds in the turn it was set in, whoever's that is (CR 500.1).
    /// </summary>
    public TurnFlag FlagForThisTurn() => new(Owner);

    /// <summary>
    /// <see cref="FlagForThisTurn()"/> about the object itself ("the first
    /// time … each turn"), kept on the object under <paramref name="line"/>, the
    /// printed line that asks: a new object has done nothing (CR 400.7). Not for
    /// "triggers only once each turn"
    /// (<see cref="Majik.Core.Abilities.TriggeredAbility.OnceEachTurnLine"/>) or
    /// "activate only once each turn"
    /// (<see cref="Majik.Core.Abilities.ActivatedAbility.OnceEachTurn"/>).
    /// </summary>
    public TurnFlag FlagForThisTurn(Majik.Core.Cards.ICard card, string line)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentException.ThrowIfNullOrEmpty(line);
        return new((Majik.Core.Cards.Card)card, line);
    }

    /// <summary>
    /// #4441 — <see cref="WhileOnBattlefield"/> for a casting restriction
    /// (CR 601.3). Every static restriction on casting goes through here (guard:
    /// CastingRestrictionWiringGuardTests).
    /// </summary>
    public void RestrictCastingWhileOnBattlefield(Majik.Core.Cards.ICard card, Func<Action> register) =>
        WhileOnBattlefield(card, register);

    /// <summary>
    /// #4006 — a factory whose replacement effects come from a static ability
    /// of the permanent (CR 611.3a, 614: Doubling Season, Worship, Containment
    /// Priest) builds its card with <paramref name="build"/>, which registers
    /// them on the bus it is handed; they are held on the game's bus only while
    /// the card is on the battlefield (<see cref="WhileOnBattlefield"/>), never
    /// from the library, hand or graveyard. The effects read the card's state
    /// when they apply (its zone, its controller), so the same objects are
    /// registered each time it enters.
    /// </summary>
    public TCard ReplacementsWhileOnBattlefield<TCard>(Func<ReplacementBus, TCard> build)
        where TCard : Majik.Core.Cards.ICard
    {
        ArgumentNullException.ThrowIfNull(build);
        var made = new ReplacementBus();
        var card = build(made);
        var effects = made.All;
        if (effects.Count == 0) return card;
        var game = Services.Replacements;
        // Held as any permanent, not as the kind of card built: one of another kind may copy it (CR 707.2).
        var source = card as Majik.Core.Cards.Permanent;
        WhileOnBattlefield(card, () =>
        {
            foreach (var e in effects) game.RegisterAny(e, source);
            return () =>
            {
                foreach (var e in effects) game.UnregisterAny(e);
            };
        });
        return card;
    }

    /// <summary>
    /// #4006 — a factory whose replacement effects apply outside the
    /// battlefield builds its card with <paramref name="build"/> against the
    /// game's bus, registered for the game (the lifetime rule's "when the card
    /// is built"): how the card itself enters (CR 614.1c-d, 614.12: enters
    /// tapped, with counters, as a copy), what it does from its own zone
    /// (dredge from the graveyard, CR 702.52a) and game rules a card only
    /// introduces (finality counters, CR 122.1h), which outlast the card.
    /// </summary>
    public TCard ReplacementsForTheGame<TCard>(Func<ReplacementBus, TCard> build)
        where TCard : Majik.Core.Cards.ICard
    {
        ArgumentNullException.ThrowIfNull(build);
        return build(Services.Replacements);
    }

    /// <summary>The permanent's current controller (CR 108.4), else its owner.</summary>
    public static Player ControllerOf(Majik.Core.Cards.ICard card) =>
        card.Controller ?? card.Owner ?? throw new InvalidOperationException($"{card.Name} has no owner.");
}

/// <summary>Something that has or has not happened this turn
/// (<see cref="CardBuildContext.FlagForThisTurn()"/>). It is read against the
/// game's turn number, so nothing has to clear it and a copy of the game reads
/// its own. One made with no game (<c>new TurnFlag()</c>, a card built for its
/// shape) stays set once set.</summary>
public sealed class TurnFlag
{
    private readonly Player? _player;
    private readonly Majik.Core.Cards.Card? _card;
    private readonly Cards.AbilityUseKey? _key;
    private int? _setOn;

    public TurnFlag()
    {
    }

    internal TurnFlag(Player player) => _player = player;

    internal TurnFlag(Majik.Core.Cards.Card card, string line) => (_card, _key) = (card, "flag:" + line);

    private int Turn => (_card?.Owner ?? _player)?.Game?.TurnNumber ?? 0;

    public bool IsSet => _card is null ? _setOn == Turn : _card.TimesActivatedOnTurn(_key!, Turn) > 0;

    public void Set()
    {
        if (_card is null) _setOn = Turn;
        else _card.NoteActivatedOnTurn(_key!, Turn);
    }
}
