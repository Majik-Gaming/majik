using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// CR 604.3 / 208.2a — a characteristic-defining ability that sets power,
/// toughness or both ("Tarmogoyf's power is equal to …"). It is the object's
/// own ability, not a continuous effect something has to register: it works in
/// every zone, and on the battlefield it applies in layer 7a (CR 613.4a), so
/// later layers, counters included, build on it, and an effect that removes
/// all abilities (layer 6) removes it. It is a copiable value (CR 707.2).
///
/// <para>Declare it where the card is built (<c>Create(Player)</c>) with
/// <see cref="Creature.DefinePowerToughness"/>, or on a token with
/// <c>TokenFactory.TokenSpec.DefinedPowerToughness</c>. The values read the
/// game through <see cref="CharacteristicContext"/> and capture nothing, so a
/// copy or a search-sandbox clone evaluates them for itself.</para>
/// </summary>
/// <param name="Power">Null when the printed power is a number.</param>
/// <param name="Toughness">Null when the printed toughness is a number.</param>
public sealed record CharacteristicPowerToughness(
    Func<CharacteristicContext, int>? Power = null,
    Func<CharacteristicContext, int>? Toughness = null)
{
    /// <summary>"Power and toughness are each equal to …".</summary>
    public static CharacteristicPowerToughness Each(Func<CharacteristicContext, int> value) => new(value, value);

    // A typed count that needs no source object can also be read by a spell copy, which shares the original card.
    internal Layers.Quantity.CountOf? SourceIndependentCount { get; init; }
    internal PaymentCharacteristicRead? PaymentRead { get; init; }

    /// <summary>The same numbers as data, when a definition gives them: what a payment search and the layer board read
    /// instead of the functions, which only the live game can answer.</summary>
    internal Layers.PtFormula? Formula { get; init; }

    /// <summary>The numbers of a copy of the creature spell, which has no object of its own to be the source (CR 707.10);
    /// null when one of them asks something of its source.</summary>
    internal Layers.PtFormula? ReadWithoutASource => SourceIndependentCount is { } count ? Layers.PtFormula.Each(count)
        : Formula is { } formula && Effects.LiveDefinition.NeedsNoSource(formula.Power)
            && Effects.LiveDefinition.NeedsNoSource(formula.Toughness) ? formula : null;
}

/// <summary>What an object's own power and toughness ability
/// (<see cref="CharacteristicPowerToughness"/>, <see cref="PowerToughnessModifier"/>)
/// reads: itself, "you" and the players.</summary>
public sealed class CharacteristicContext
{
    private readonly Effects.ContinuousEffectsService? _layers;
    private readonly bool _proposedSpell;
    private readonly bool _inLayerPass;

    private CharacteristicContext(Permanent self, Player you, IReadOnlyList<Player> players,
        Effects.ContinuousEffectsService? layers, bool proposedSpell = false, bool inLayerPass = false)
    {
        Self = self;
        You = you;
        Players = players;
        _layers = layers;
        _proposedSpell = proposedSpell;
        _inLayerPass = inLayerPass;
    }

    /// <summary>The object whose ability this is ("each other artifact").</summary>
    public Permanent Self { get; }

    /// <summary>The object's controller on the battlefield or stack, else its
    /// owner (CR 108.4a, 109.5).</summary>
    public Player You { get; }

    /// <summary>Every player in the game. A card built outside a game knows only <see cref="You"/>.</summary>
    public IReadOnlyList<Player> Players { get; }

    /// <param name="layers">The game's layer system: its player roster and
    /// effective types. Defaults to the one the object is wired to.</param>
    /// <param name="inLayerPass">The answer is kept with the permanent's layer result, so counts may be shared
    /// between the objects of one generation.</param>
    internal static CharacteristicContext? For(Permanent source, Effects.ContinuousEffectsService? layers = null, bool inLayerPass = false)
    {
        var you = source.Zone is ZoneType.Battlefield or ZoneType.Stack
            ? source.Controller ?? source.Owner
            : source.Owner ?? source.Controller;
        if (you is null) return null;
        layers ??= source.ActiveEffects;
        // A cardless spell copy has no zone registration. Its controller still
        // supplies the game's roster for characteristic-defining abilities (CR 604.3).
        if (layers is null && source.Zone == ZoneType.Stack)
            layers = you.Game?.Services.Effects;
        var players = layers?.PlayersProvider?.Invoke()?.ToList();
        return new CharacteristicContext(source, you, players ?? [you], layers, inLayerPass: inLayerPass);
    }

    // CR 601.2a, 109.5. The caster is "you" on the proposed stack object.
    // Cost previews and casts from other zones can still hold its card in
    // the origin zone. The characteristic must read the board as proposed.
    internal static CharacteristicContext ForSpell(Permanent source, Player caster) =>
        new(source, caster, caster.Game?.Players ?? [caster],
            caster.Game?.Services.Effects ?? source.ActiveEffects, proposedSpell: true);

    // CR 109.5, 604.3, 707.2: what the ability of a copied object would read once "you" controls the copy. The copied
    // object stays where it is, so a card in a graveyard still counts itself.
    internal static CharacteristicContext ForCopy(Permanent copied, Player you) =>
        new(copied, you, you.Game?.Players ?? [you], you.Game?.Services.Effects ?? copied.ActiveEffects);

    public IEnumerable<ICard> YourGraveyard => CardsOutsideTheStack(You.Zones.Graveyard.GetCards());

    public IEnumerable<ICard> AllGraveyards =>
        CardsOutsideTheStack(Players.SelectMany(p => p.Zones.Graveyard.GetCards()));

    public IEnumerable<ICard> OpponentsGraveyards => CardsOutsideTheStack(
        Players.Where(p => !ReferenceEquals(p, You)).SelectMany(p => p.Zones.Graveyard.GetCards()));

    public IEnumerable<ICard> CardsYouOwnInExile =>
        CardsOutsideTheStack(Players.SelectMany(p => p.Zones.Exile.GetCards())).Where(c => ReferenceEquals(c.Owner, You));

    private IEnumerable<ICard> CardsOutsideTheStack(IEnumerable<ICard> cards) =>
        _proposedSpell ? cards.Where(card => !ReferenceEquals(card, Self)) : cards;

    /// <summary>
    /// The permanents of <paramref name="type"/> you control, wherever their
    /// owner's zone lists them. Types are read after layer 4 (an animated land
    /// is a creature); the read never runs layer 7, so a creature counting
    /// itself does not re-enter its own layer pass.
    /// </summary>
    public IEnumerable<ICard> PermanentsYouControl(CardType type) =>
        Players.SelectMany(p => p.Zones.Battlefield.GetCards())
            .Where(c => ReferenceEquals(c.Controller ?? c.Owner, You))
            .Where(c => CurrentCharacteristics.HasType(c, type));

    /// <summary>CR 207.2c — basic land types among lands you control.</summary>
    public int Domain => Rules.Domain.CountTypes(You, _layers);

    /// <summary>Read a live count using this object's controller or owner (CR 109.5).</summary>
    internal int Read(Layers.Quantity quantity)
    {
        var scope = new Effects.LiveScope(Self, You, _layers) { ProposedSpell = _proposedSpell ? Self : null };
        return _inLayerPass ? Effects.LiveDefinition.EvaluateInPass(quantity, scope) : Effects.LiveDefinition.Evaluate(quantity, scope);
    }

    /// <summary>Colour after layer 5 (CR 613.1e), without running layer 7.</summary>
    public static bool IsColorless(ICard card) =>
        (card is Permanent { ActiveEffects: { } layers } p ? layers.EffectiveColors(p) : CardColors.GetColors(card)).Count == 0;
}
