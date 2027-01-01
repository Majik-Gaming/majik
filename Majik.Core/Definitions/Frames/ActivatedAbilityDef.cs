using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 602 — "[cost]: [effect]". The costs are the comma-separated parts in printed order,
/// the targets are chosen as the ability is put on the stack (CR 602.2b) and the effect is
/// done as it resolves. The runtime <see cref="ActivatedAbility"/> it makes holds this
/// record and its card, is <see cref="ActivatedAbility.RebindSafe"/> and so goes through
/// the existing re-sourcing (CR 707.2); the game clone remaps its card like any other.
/// A mana ability (CR 605.1a) is such an ability that meets the rule, a computed property.
/// A loyalty ability (CR 606) is not this record: it is <see cref="LoyaltyAbilityDef"/>, whose cost is a number.
/// </summary>
public sealed record ActivatedAbilityDef : FrameDef
{
    internal override PaymentSight PaymentSight => PaymentSight.Activated;

    internal override bool CanCopyAsException => ActivatedFrom is null && !Reads.Any() && Sets is null;

    public ActivatedAbilityDef(Seq<CostDef> costs, Seq<TargetSpec> targets, EffectDef effect, TimingDef timing, string? flavorWord = null)
    {
        if (flavorWord is { Length: 0 }) throw new ArgumentException("A flavor word is a word.", nameof(flavorWord));
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentNullException.ThrowIfNull(timing);
        DefinitionTargets.RefuseRuntimeBound(targets, effect);
        Costs = costs;
        Targets = targets;
        Effect = effect;
        Timing = timing;
        FlavorWord = flavorWord;
    }

    [Metadata.DefinitionConstructor]
    private static ActivatedAbilityDef FromDefinition(Seq<CostDef> costs, EffectDef effect, Seq<TargetSpec> targets = default,
        TimingDef? timing = null, string? flavorWord = null) => new(costs, targets, effect, timing ?? TimingDef.AnyTime, flavorWord);

    public Seq<CostDef> Costs { get; }

    public Seq<TargetSpec> Targets { get; }

    public EffectDef Effect { get; internal init; }

    public TimingDef Timing { get; }

    /// <summary>The word the printed ability starts with ("Leap of Faith — {3}: ..."). It has no rules meaning (CR 207.2c): the ability
    /// does what its costs and effect say, and a word that stands for a rule is no flavor word.</summary>
    public string? FlavorWord { get; }

    /// <summary>CR 702.142. This activated ability is a boast ability.</summary>
    public bool Boast { get; init; }

    /// <summary>The reader's activated form of a CR 702.178 conditional grant.</summary>
    public bool MaxSpeed { get; init; }

    /// <summary>CR 601.2f, 602.2b. The reduction is measured when the activator prices this ability.</summary>
    public ActivationCostReduction? CostsLess { get; init; }

    /// <summary>CR 113.6b. The zone specified by the ability, if its costs do not specify it.</summary>
    public Zones.ZoneType? ActivatedFrom { get; init; }

    internal override IEnumerable<LinkDef> Reads => Effect.Links;

    internal override string? TokenAbilitySourceIn(DefinitionSourceWriter writer) =>
        QuotedAbility.LegacyActivationSource(this, writer);

    internal override void Materialize(FrameBuildContext context) => Materialize(context, printedLine: null);

    internal void Materialize(FrameBuildContext context, string? printedLine)
    {
        // CR 702.122a. Crew is a keyword line: the card carries its marker with the number, as a card built from its text does.
        if (Effect is EffectDef.BecomeCrewed && Costs is [CostDef.TapTotalPower { Crews: true } tap])
            context.AddMarker(new KeywordAbility("Crew", context.Card, context.Owner, tap.Power));
        // CR 702.184a. Station is a keyword ability: the card carries its marker too.
        if (Keywords.Station.Is(this))
            context.AddMarker(new KeywordAbility(Keywords.Station.Keyword, context.Card, context.Owner));
        if (Keywords.LevelUp.CostOf(this) is not null)
            context.AddMarker(new KeywordAbility(Keywords.LevelUp.Keyword, context.Card, context.Owner));
        context.Add(Bind(context.Card, context.Owner, printedLine), atMaxSpeed: MaxSpeed);
    }

    internal ActivatedAbility Bind(Cards.ICard card, Players.Player owner, string? printedLine = null)
    {
        // The family that defines this frame prints its line (#6145); none is named here.
        var labelOnly = false;
        printedLine ??= AbilitySource.PrintedLine(this, out labelOnly);
        if (MaxSpeed) printedLine = Keywords.SpeedRules.GrantedText(printedLine) ?? printedLine;
        // Only a multipart cost can tap both the source and a chosen permanent.
        var cost = new CostContext(card, owner) { TapsSource = Costs.Count > 1 && Costs.Any(part => part is CostDef.TapSelf) };
        var effect = Effect;
        var description = (labelOnly ? null : printedLine) ?? $"{card.Name}: ability";
        // A crew line is short: the effect reads with what it does (CR 702.122a).
        if (effect is EffectDef.BecomeCrewed && printedLine is not null) description = EffectDef.BecomeCrewed.TextOf(printedLine);
        var ability = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: effect is EffectDef.ReturnCostCard returned
                ? BindReturnCosts(cost, returned.Under)
                : Costs.Select(part => part.Bind(cost)).ToList(),
            effects: [new BoundEffect(effect, card, description)],
            targetRequests: Targets.Select(spec => TargetRequest.For(spec, effect)).ToList(),
            canActivateCheckCtx: Timing.Gate,
            sorcerySpeed: Timing.SorcerySpeed,
            rebindSafe: true,
            damageDivision: (effect as EffectDef.DividedAmongTargets)?.Division)
        {
            Definition = this,
            AttachesSourceToTarget = effect is EffectDef.AttachSource { Bearer: Affected.Target },
            WouldChangeSourceSomething = effect.WouldChangeSource,
            ExilesGraveyardCards = ExilesFromGraveyards(effect),
            ActivatedFrom = ActivatedFrom,
            OnceEachTurn = Timing.OnceEachTurn,
            AnyPlayerMayActivate = Timing.AnyPlayerMayActivate,
            Label = printedLine ?? FlavorWord,
            KeywordName = Boast ? Keywords.BoastAbility.Keyword : null,
        };
        return ability;
    }

    // The bots hold an ability whose first act exiles graveyard cards until there is a graveyard to answer.
    private static bool ExilesFromGraveyards(EffectDef effect) => effect is EffectDef.ExileFromGraveyards
        || effect is EffectDef.Instructions { Steps: [EffectDef.ExileFromGraveyards, ..] };

    // Only this frame needs the committed identity of its sacrifice (CR 400.7j).
    private IReadOnlyList<Costs.ICost> BindReturnCosts(CostContext context, ReturnedUnder under)
    {
        var costs = new List<Costs.ICost>(Costs.Count);
        foreach (var part in Costs)
            costs.Add(part is CostDef.Sacrifice { Count: 1, Group: null } sacrifice
                ? sacrifice.BindForReturn(context, under)
                : part.Bind(context));
        return costs;
    }

    internal sealed class BoundEffect(EffectDef node, Cards.ICard card, string description) : IEffect
    {
        internal EffectDef Node { get; } = node;
        internal Cards.ICard Source => card;
        public string Description { get; } = description;
        public ValueTask ExecuteAsync(ResolutionContext resolution) => Node.Resolve(new EffectContext(resolution, card));
    }
}
