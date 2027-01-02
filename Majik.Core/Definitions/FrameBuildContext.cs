using Majik.Core.CardText;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>Where the runtime objects a frame makes go (<see cref="FrameDef.Materialize"/>): onto
/// the card being built, or, for a copy effect (CR 707.2), onto the permanent that is the copy,
/// for as long as the copy lasts. A frame never knows which; it asks the context.</summary>
internal interface IFrameHost
{
    /// <summary>An ability of the card or of the copy.</summary>
    void Add(IAbility ability);

    /// <summary>A replacement effect of the card or of the copy (CR 614.12: as it enters).</summary>
    void Replace<TIntent>(IReplacementEffect<TIntent> replacement, IAbility? requirement) where TIntent : class;

    void WhileInZone(ZoneType zone, Func<Action> register);
}

/// <summary>What a frame is materialized onto: the card being built, or the permanent that is a
/// copy of one, and the build context (the owner, and the game's services when a game builds it).</summary>
public sealed class FrameBuildContext
{
    private readonly IFrameHost? _host;
    private readonly Card _card;
    private readonly ContinuousEffectsService? _effects;
    internal FaceParagraph? SourceParagraph { private get; set; }
    internal int FaceOrdinal { get; }
    internal string PrintedSourceName => _copiedName ?? _card.PrintedName;
    private readonly string? _copiedName;

    internal FrameBuildContext(Card card, CardBuildContext build, int faceOrdinal, IFrameHost? host = null,
        string? copiedName = null)
    {
        _card = card;
        _build = build;
        _host = host;
        _copiedName = copiedName;
        FaceOrdinal = faceOrdinal;
    }

    /// <summary>The card being built, or the permanent that is the copy.</summary>
    public ICard Card => _card;

    // CR 400.7, 707.2: a battlefield copy's off-field values cannot replace the underlying card's values.
    internal void SetOffBattlefieldCharacteristics(OffBattlefieldCharacteristicsDef characteristics)
    {
        if (_host is null)
            _card.SetOffBattlefieldCharacteristics(characteristics.Types, characteristics.Subtypes,
                characteristics.Power, characteristics.Toughness);
    }

    internal FrameBuildContext(Card card, int faceOrdinal, ContinuousEffectsService? effects = null)
    {
        _card = card;
        FaceOrdinal = faceOrdinal;
        _effects = effects;
    }

    private readonly CardBuildContext? _build;
    public CardBuildContext Build => _build ?? throw new InvalidOperationException("This face has no build services.");

    public Player Owner => Build.Owner;

    /// <summary>Put an ability on the card, or on the copy for as long as it lasts.</summary>
    internal IAbility Add(IAbility ability, bool atMaxSpeed = false)
    {
        if (atMaxSpeed && _condition is not null)
            throw new NotSupportedException($"{_card.Name}: an ability cannot be under two conditions yet.");
        var condition = atMaxSpeed ? Keywords.SpeedRules.Condition : _condition;
        if (condition is not null) ability = condition.Grant(ability, (SourceParagraph ?? _conditionParagraph)?.Text);
        if (_gate is { } gate) _card.GateAbility(ability, gate);
        if (_host is not null) _host.Add(ability);
        else _card.AddFaceAbility(FaceOrdinal, ability, SourceParagraph ?? _conditionParagraph);
        return ability is ConditionalSelfGrant grant ? grant.Ability : ability;
    }

    // Set while the abilities of a section are materialized.
    private SectionGate? _gate;
    private Effects.AbilityCondition? _condition;
    private FaceParagraph? _conditionParagraph;

    /// <summary>What <paramref name="materialize"/> adds is the permanent's only while <paramref name="condition"/>
    /// holds (CR 611.3a): max speed or a station symbol.</summary>
    internal void Under(Effects.AbilityCondition condition, Action materialize)
    {
        if (_condition is not null)
            throw new NotSupportedException($"{_card.Name}: an ability cannot be under two conditions yet.");
        _condition = condition;
        _conditionParagraph = SourceParagraph;
        try { materialize(); }
        finally { (SourceParagraph, _condition, _conditionParagraph) = (_conditionParagraph, null, null); }
    }

    /// <summary>The face being materialized, for a frame that carries abilities of its own.</summary>
    internal (CardDefinition Definition, PrintedFace Printed)? Face { get; set; }

    /// <summary>The abilities printed in a section of a Class or a Case: the permanent has them only while
    /// <paramref name="gate"/> holds (CR 717.2a, 720.3c).</summary>
    internal void AddSection(SectionGate gate, Seq<FrameDef> frames)
    {
        var (paragraph, outer) = (SourceParagraph, _gate);
        _gate = gate;
        foreach (var frame in frames)
        {
            SourceParagraph = frame.SourceParagraph;
            frame.Materialize(this);
        }
        (SourceParagraph, _gate) = (paragraph, outer);
    }

    /// <summary>One ability under <paramref name="gate"/>.</summary>
    internal void Add(IAbility ability, SectionGate gate)
    {
        _card.GateAbility(ability, gate);
        Add(ability);
    }

    private void RefuseInASection()
    {
        if (_gate is not null)
            throw new NotSupportedException($"{_card.Name}: a section's replacement or static ability has no frame yet.");
    }

    // The existing binder returns unattached abilities. Put them on this face or
    // copy through the same host as any other frame.
    internal void AddPrintedActivation(string line, string faceName)
    {
        var abilities = OracleActivatedAbilityBinder.RebuildActivatedAbilities(
            line, (Permanent)Card, Owner, faceName);
        foreach (var ability in abilities) Add(ability);
    }

    // CR 707.2. A copy effect gets its keyword markers from the copiable values.
    internal void AddMarker(KeywordAbility marker)
    {
        if (_host is null || _condition is not null) Add(marker);
    }

    // CR 113.6, 602.2. Both the marker and the activation belong to this face.
    internal void AddZoneKeyword(ZoneKeywordDef frame)
    {
        var owner = Owner;
        var activation = Keywords.ZoneKeywords.BuildDefined(Card, owner, frame)
            ?? throw new NotSupportedException($"{Card.Name}: no zone activation for {frame.AsPrinted().Printed}.");
        AddMarker(new KeywordAbility(frame.Marker.Name, Card, owner, frame.Marker.Value) { Parameter = frame.Parameter });
        Add(activation);
    }

    private bool _hasCyclingMarker;

    // CR 702.29e: each typecycling activation is a kind of cycling. They share
    // one family marker, and each keeps its own typecycling marker and ability.
    internal void AddCyclingMarker()
    {
        if (_hasCyclingMarker) return;
        _hasCyclingMarker = true;
        AddMarker(new KeywordAbility(Keywords.ZoneKeywords.Cycling, Card, Owner));
    }

    // A copy effect on a permanent does not change the physical card's cast costs.
    internal void PrintedKicker(KickerDef cost)
    {
        RefuseInASection();
        if (_host is null && FaceOrdinal == 0) _card.AddPrintedKicker(cost);
    }

    internal void PrintedDiscardCast(DiscardCastKind kind, ValueObjects.ManaCost price)
    {
        RefuseInASection();
        // CR 712.8a — the card's front is the face it uses in hand and graveyard.
        if (_host is not null || FaceOrdinal != 0) return;
        if (kind == DiscardCastKind.Madness) _card.SetPrintedMadness(price);
        else _card.SetPrintedMayhem(price);
    }

    // CR 118.9, 707.2. A copy effect does not change what the physical card is cast for.
    internal void PrintedAlternativeCost(Costs.PrintedAlternativeCostSpec price)
    {
        RefuseInASection();
        if (_condition is not null || FaceOrdinal != 0)
            throw new NotSupportedException("A printed alternative price requires an unconditional front-face ability.");
        if (TurnCastPrice.Of(price.Keyword) is { } row)
        {
            if (_host is null)
            {
                _card.SetPrintedTurnPrice(price);
                if (row.Keyword is AlternativePriceKeyword.Prowl or AlternativePriceKeyword.Freerunning)
                    _build?.Services.TurnState.TrackCombatPrices();
            }
            AddMarker(new KeywordAbility(row.Kind, Card, Owner) { Parameter = price.Mana.ToBraceString() });
            if (row.Brings != PriceBrings.Nothing)
            {
                if (_card is not Permanent permanent)
                    throw new NotSupportedException($"{row.Kind} requires a permanent spell.");
                foreach (var brought in PaidPriceAbilities.BroughtTo(permanent, Owner, row)) Add(brought);
            }
            return;
        }
        if (_host is null) _card.SetPrintedAlternativeCost(price);
    }

    internal void PrintedGraveyardCast(string cost)
    {
        RefuseInASection();
        if (_condition is not null || FaceOrdinal != 0)
            throw new NotSupportedException("A graveyard cast price requires an unconditional front-face ability.");
        if (_host is null) _card.PrintedGraveyardCastCost = cost;
    }

    internal void PrintedGraveyardKeywordCast(AlternativePriceKeyword keyword)
    {
        RefuseInASection();
        if (_condition is not null || FaceOrdinal != 0)
            throw new NotSupportedException("A graveyard cast by a keyword requires an unconditional front-face ability.");
        if (_host is null) _card.PrintedGraveyardKeyword = keyword;
    }

    internal void PrintedFlashback(CardData.FlashbackDescriptor flashback)
    {
        RefuseInASection();
        if (_host is null) _card.SetPrintedFlashback(flashback);
    }

    internal void PrintedSuspend(SuspendAlternativeCost suspend)
    {
        RefuseInASection();
        if (_host is null) _card.SetPrintedSuspend(suspend);
    }

    // CR 702.138a, 707.2. Only the physical card is cast, so only it records the graveyard cast.
    internal void PrintedEscape(CardData.EscapeDescriptor escape)
    {
        RefuseInASection();
        if (_host is null) _card.SetPrintedEscape(escape);
    }

    internal void PrintedHarmonize(ValueObjects.ManaCost cost)
    {
        RefuseInASection();
        if (_host is null) _card.PrintedHarmonize = cost;
    }

    // CR 702.157b, 707.2. Only the physical face contributes a cost to cast the card.
    private int _squadOrdinal;

    internal SquadInstance PrintedSquad(ValueObjects.ManaCost price)
    {
        RefuseInASection();
        if (_condition is not null || FaceOrdinal != 0)
            throw new NotSupportedException("Printed squad requires an unconditional front-face ability.");
        var instance = new SquadInstance(PrintedSourceName, _squadOrdinal++, price);
        if (_host is null) _card.AddPrintedSquad(price, instance.Ordinal);
        return instance;
    }

    // CR 702.175, 707.2: the hosted entry trigger belongs to the copied definition.
    // Only a physical build contributes a cast choice for the card in hand.
    internal void PrintedOffspring(OffspringPayment payment)
    {
        RefuseInASection();
        if (_condition is not null || FaceOrdinal != 0)
            throw new NotSupportedException("Printed Offspring requires an unconditional front-face ability.");
        if (_host is null) _card.AddPrintedOffspring(payment);
    }

    /// <summary>Register a replacement effect for the card, or for the copy for as long as it lasts.</summary>
    internal void Replace<TIntent>(IReplacementEffect<TIntent> replacement, IAbility? standingAbility = null) where TIntent : class
    {
        if (standingAbility is null) RefuseInASection();
        IAbility? requirement = standingAbility ?? (_condition is not null ? new ReplacementAbility() : null);
        if (standingAbility is null && requirement is not null) Add(requirement);
        if (_host is null)
            Build.Services.Replacements.Register(new FaceReplacement<TIntent>(_card, FaceOrdinal, replacement, requirement: requirement));
        else _host.Replace(replacement, requirement);
    }

    private sealed class ReplacementAbility : IAbility;
    internal class StaticAbility : IAbility;

    internal void DefinePowerToughness(Func<CharacteristicPowerToughness> bind)
    {
        RefuseInASection();
        if (_condition is not null || FaceOrdinal != 0)
            throw new NotSupportedException($"{_card.Name}: a characteristic-defining ability must work on its printed face in every zone.");

        // Layer 1 carries the bound characteristic onto copies without replacing the receiver's printed ability.
        if (_host is null)
        {
            if (_card is not Permanent body || !CurrentCharacteristics.HasType(body, CardType.Creature))
                throw new NotSupportedException($"{_card.Name}: this characteristic-defining ability needs a creature.");
            body.DefinePowerToughness(bind());
        }
    }

    internal void WhileOnBattlefield(
        FrameDef frame, Func<Permanent, IReadOnlyList<ContinuousEffect>> build, bool requireAbility = false,
        bool inASection = false, StaticAbility? marker = null, Func<Permanent, IAbility, Action>? register = null)
    {
        // CR 717.2a. A section's static ability is there only while the section is open. That is asked of the
        // required marker, so only a caller whose every effect depends on it may say it can stand in a section.
        if (inASection && !requireAbility)
            throw new ArgumentException("A static ability in a section needs its marker.", nameof(inASection));
        var condition = _condition;
        var requirement = condition is not null || requireAbility || register is not null ? Add(marker ?? new StaticAbility()) : null;
        WhileOnBattlefield(Effects(build, requirement, register),
            condition is null ? frame : condition.Printed(frame) with { SourceParagraph = SourceParagraph }, inASection);
    }

    /// <summary>A standing registration that is not a continuous effect, held while this face is on the battlefield.
    /// It is given the permanent and the marker of its ability, and answers for that ability (CR 604.1, 611.3a).</summary>
    internal void WhileOnBattlefield(FrameDef frame, StaticAbility marker, Func<Permanent, IAbility, Func<Action>> register, bool inASection = false)
    {
        if (!inASection) RefuseInASection();
        var source = (Permanent)Card;
        var held = register(source, Add(marker));
        WhileOnBattlefield(held, frame, inASection);
    }

    /// <summary>CR 611.3, 615.12. Register the printed face's damage prevention prohibition while it is on the battlefield.</summary>
    internal void WhileOnBattlefield(FrameDef frame, StaticAbility marker,
        Func<Permanent, IAbility, IDamagePreventionSuppressor> suppression) =>
        WhileOnBattlefield(frame, marker, (source, ability) => () =>
        {
            if ((source.Controller ?? source.Owner)?.Replacements is not { } bus) return static () => { };
            var rule = suppression(source, ability);
            bus.RegisterSuppressor(rule);
            return () => bus.UnregisterSuppressor(rule);
        });

    /// <summary>A standing zone permission follows this face's current static ability and controller (CR 611.3a),
    /// and is off while its source is phased out (CR 702.26b).</summary>
    internal void WhileOnBattlefield(FrameDef frame, StaticAbility marker, ZonePlayPermission permission,
        Func<Permanent, Player, bool>? condition = null) =>
        WhileOnBattlefield(frame, marker, (source, ability) =>
        {
            var restriction = permission.While;
            var active = permission with
            {
                While = player => source.IsPresentOnBattlefield && ReferenceEquals(player, source.Controller)
                    && source.HasAttachedAbility(ability) && restriction?.Invoke(player) != false
                    && condition?.Invoke(source, player) != false,
            };
            return () =>
            {
                // CR 613.1f — the marker above answers, so an ability given later is kept.
                using var marked = Majik.Core.Effects.StandingSource.Of(null);
                var controller = source.Controller ?? source.Owner;
                if (controller is null) return static () => { };
                var token = new object();
                ZonePlayPermissions.Add(token, controller, active);
                return () => ZonePlayPermissions.Remove(token);
            };
        });

    /// <summary>
    /// CR 604.1, 611.3a: a static ability of a definition card, held as the layer engine's own record. Its effect
    /// is made as the permanent enters and removed as it leaves, applies only while the permanent has the ability
    /// (CR 613.1f) and comes onto a copy through the same host as every frame (CR 707.2).
    /// </summary>
    internal void AddStatic(AbilityDef.Static ability)
    {
        var zone = ability.FunctionsIn is null ? ZoneType.Battlefield : ZoneType.Graveyard;
        var build = BuildStatic(ability, zone, ownSymbolEffect: _condition is not null && ability.Effect.Affects is SourceSelector);
        var requirement = Add(new StaticAbility());
        WhileInZone(zone, Effects(source => [build.For(source)], requirement));
    }

    internal void AddStaticPair(StaticBonusPair pair)
    {
        var sourceBonus = BuildStatic(pair.SourceBonus, ZoneType.Battlefield);
        var groupBonus = BuildStatic(pair.GroupBonus, ZoneType.Battlefield);
        WhileOnBattlefield(pair, source => [sourceBonus.For(source), groupBonus.For(source)], requireAbility: true);
    }

    internal void AddAttachedBonuses(StaticAttachedBonuses frame)
    {
        var builds = frame.Bonuses.Select(arm => BuildStatic(arm, ZoneType.Battlefield)).ToArray();
        WhileOnBattlefield(frame, source => [.. builds.Select(build => build.For(source))], requireAbility: true);
    }

    private readonly record struct StaticEffectBuild(ContinuousEffectDef Effect, Layer Layer, ZoneType Zone,
        GrantedAbility? Granted, TriggeredAbilityDef? NamesGranter, bool OwnSymbolEffect)
    {
        internal DefinedStaticEffect For(Permanent source) => new(Effect, Layer, source,
            grant: Granted is null ? null
                : new AbilityGrant(NamesGranter is null ? Granted : GrantedAbility.Triggered(NamesGranter, source)),
            zone: Zone) { IsOwnSymbolEffect = OwnSymbolEffect };
    }

    private StaticEffectBuild BuildStatic(AbilityDef.Static ability, ZoneType zone, bool ownSymbolEffect = false)
    {
        var layer = LayerOf(ability);
        // LayerOf has verified which ability objects this effect can give.
        GrantedAbility? granted = null;
        List<GrantedAbility>? grants = null;
        foreach (var part in ability.Effect.Parts)
        {
            if (part is not LayerPart.Abilities { Change: AbilityChange.AddAbilities add }) continue;
            foreach (var added in add.Added)
            {
                var next = added switch
                {
                    // A trigger that names its granter is built for that source by StaticEffectBuild.For.
                    TriggeredAbilityDef trigger => GrantedAbility.Triggered(trigger),
                    ActivatedAbilityDef activation => StaticActivatedAbilityGrant.Granted(activation),
                    NoMaximumHandSizeDef handSize => new GrantedAbility(handSize, bearer => [handSize.Bind(bearer)]),
                    AbilityDef.Keyword { Value: null } keyword when IsGrantableTriggeredKeyword(keyword) =>
                        GrantedAbility.Keyword(keyword.Name),
                    AbilityDef.Keyword { Name: PrintedManaWardDef.WardKeyword, Value: > 0 and var amount } =>
                        GrantedAbility.Ward(amount),
                    ProtectionGrantDef protection => GrantedAbility.Protection(protection.Quality, protection.Text),
                    _ => null,
                };
                if (next is null) continue;
                if (granted is null) granted = next;
                else (grants ??= [granted]).Add(next);
            }
        }
        // CR 613.1f. Several objects of one effect have one source and timestamp, so one grant makes them all.
        if (grants is { } combined)
            granted = new GrantedAbility(combined[0].Def, bearer => [.. combined.SelectMany(grant => grant.Build(bearer))]);
        // CR 201.5a. A quote that names its granter is given by this object, so its grant is made for it.
        var naming = granted?.Def as TriggeredAbilityDef is { NamesGranter: true } named ? named : null;
        return new(ability.Effect, layer, zone, granted, naming, ownSymbolEffect);
    }

    // A group can add creature types in layer 4, set a fixed base in 7b, or do both (CR 613.1d, 613.4b).
    // A static animation can also grant abilities in layer 6.
    // The other frames use their power and toughness modifier's layer, or layer 6 for a grant alone. A static
    // ability on its own source, over a battlefield group or over the attached permanent can give a quoted trigger
    // beside the keywords (CR 613.1f); on its source its condition is its selector, asked as the first part applies
    // (CR 613.6). An animation of the source replaces its creature types
    // (CR 205.1a), sets its base power and toughness and can give one quoted activated ability.
    // A definition that asks for more is refused until there is a frame that applies it (CR 613.1).
    internal Layer LayerOf(AbilityDef.Static ability)
    {
        if (ability.CharacteristicDefining)
            throw new NotSupportedException(
                $"{_card.Name}: a static ability that functions in every zone has no frame yet (CR 604.3, 113.6b).");
        if (ability.Effect.Duration != DurationDef.WhileAbilityExists)
            throw new NotSupportedException(
                $"{_card.Name}: a static ability needs the duration while its ability exists (CR 611.3a).");
        var parts = ability.Effect.Parts;
        if (ability.FunctionsIn is { } zones && (zones.Count != 1 || !zones.Contains(ZoneType.Graveyard)
            || ability.Effect.Affects is not ZoneSelector { Zone: ZoneType.Battlefield }
            || parts is not [LayerPart.Abilities { Change: AbilityChange.AddAbilities { Added: [var keyword] } }]
            || !IsMarker(keyword)))
            throw new NotSupportedException(
                $"{_card.Name}: the graveyard frame grants a single keyword marker to battlefield permanents (CR 113.6b, 613.1f).");
        if (ability.Effect.Affects is ZoneSelector { Zone: ZoneType.Stack } spells
            && Layers.Legacy.LegacyBoard.SelectsBySpellAlone(spells.Filter)
            && parts.All(part => part is LayerPart.Abilities { Change: AbilityChange.AddAbilities add }
                && add.Added.All(a => a is AbilityDef.Keyword { Value: null })))
            return Layer.Abilities;
        // CR 305.7: a land type change uses layer 4 for the types and the loss of printed abilities.
        var changesLandTypes = parts is [LayerPart.Type { Change: var change }]
            && (ability.Effect.Affects is ZoneSelector { Zone: ZoneType.Battlefield } group && SelectsLands(group.Filter)
                || ability.Effect.Affects is AttachedToSelector attachedLand && SelectsLands(attachedLand.Filter))
            && change switch
            {
                TypeChange.SetLandSubtypes set => !set.LandTypes.IsDefaultOrEmpty && set.LandTypes.All(BasicLandManaColors.IsBasicLandSubtype),
                TypeChange.AddTypes([], var types, []) => !types.IsDefaultOrEmpty && types.All(BasicLandManaColors.IsBasicLandSubtype),
                _ => false,
            };
        // "Has the power, toughness, and creature types of the card exiled with it" (CR 607.2a, 613.6): one effect, first
        // in layer 4. An effect that changes the types of cards in exile is one it depends on (CR 613.8a, LayerPart.Reads).
        if (ability.Effect.Affects is SourceSelector { Filter: ObjectFilter.ExiledWithIt } && parts is
            [LayerPart.Type { Change: TypeChange.LastExiledCreatureTypes },
                LayerPart.PtSet { Formula: { Power: Quantity.OfLastExiled, Toughness: Quantity.OfLastExiled } }])
            return Layer.Type;
        var changesPt = parts.Count(p => p is LayerPart.PtModify);
        var setsBase = parts.Count(p => p is LayerPart.PtSet);
        var givesAbilities = parts.Count(p => p is LayerPart.Abilities);
        var changesType = parts.Any(p => p is LayerPart.Type);
        var changesColor = parts.Any(p => p is LayerPart.Color);
        var onItself = ability.Effect.Affects is SourceSelector;
        var transformsAttachment = !changesLandTypes && ability.Effect.Affects is AttachedToSelector
            && (changesType || changesColor || setsBase > 0 || parts.Any(p =>
                p is LayerPart.Abilities { Change: AbilityChange.RemoveAllAbilities or AbilityChange.RemoveKeywordAbility }));
        if (transformsAttachment)
        {
            // CR 613.6: the attachment supplies one set of recipients to its linked parts.
            var typed = parts.OfType<LayerPart.Type>().Select(part => part.Change).ToArray();
            if (typed is not ([] or [TypeChange.AddTypes or TypeChange.CreatureForm]
                    or [TypeChange.RemoveTypes { Types.IsEmpty: true, Supertypes.IsEmpty: true }, TypeChange.AddTypes])
                || typed.OfType<TypeChange.AddTypes>().Any(add => add.Types.Contains(CardType.Creature) && setsBase == 0)
                // CR 208.1: an object that becomes a creature needs a size.
                || typed.Any(change => change is TypeChange.CreatureForm) && setsBase == 0
                // CR 613.1f: what the effect takes goes before what it gives, or it would take its own gift.
                || parts.SkipWhile(p => p is not LayerPart.Abilities { Change: AbilityChange.AddAbilities })
                    .Any(p => p is LayerPart.Abilities { Change: AbilityChange.RemoveAllAbilities })
                || parts.Count(p => p is LayerPart.Color) > 1 || changesPt > 1 || setsBase > 1
                || parts.Any(p => p is not (LayerPart.Type or LayerPart.Color or LayerPart.Abilities or LayerPart.PtSet or LayerPart.PtModify))
                || parts.Any(p => p is LayerPart.PtSet { Formula: not { Power.Fixed: not null, Toughness.Fixed: not null } }))
                throw new NotSupportedException($"{_card.Name}: unsupported linked attachment characteristics (CR 613.6).");
        }
        else if (onItself && (changesType || setsBase > 0))
        {
            // CR 205.3d, 613.1d: the source can lose just the creature type, without changing base power or toughness.
            var losesCreature = parts is
                [LayerPart.Type { Change: TypeChange.RemoveTypes { Types: [CardType.Creature], Subtypes.IsEmpty: true, Supertypes.IsEmpty: true } }];
            var typeParts = changesType ? 2 : 0;
            if (!losesCreature && (givesAbilities > 1 || parts.Length != typeParts + 1 + givesAbilities
                || changesType && (parts is not [LayerPart.Type { Change: TypeChange.RemoveTypes removed },
                    LayerPart.Type { Change: TypeChange.AddTypes given }, LayerPart.PtSet, ..]
                    || !removed.Types.IsEmpty || !removed.Supertypes.IsEmpty
                    || !removed.Subtypes.SequenceEqual(CreatureTypes.AllSubtypes)
                    || !given.Types.IsEmpty || !given.Supertypes.IsEmpty
                    || given.Subtypes.IsEmpty || !given.Subtypes.All(CreatureTypes.IsCreatureType))
                || parts.Count(p => p is LayerPart.PtSet { Formula: { Power.Fixed: not null, Toughness.Fixed: not null } }) != 1))
                throw new NotSupportedException(
                    $"{_card.Name}: a static base size of its source can also replace creature types and grant abilities "
                    + "(CR 205.1a, 613.6).");
        }
        else if (!changesLandTypes && (changesType || setsBase > 0))
        {
            // CR 613.6: one part per layer, starting with the earliest. Adding the card type
            // Creature is an animation and still needs a size. Adding a subtype alone does not.
            var types = parts.OfType<LayerPart.Type>().FirstOrDefault()?.Change as TypeChange.AddTypes;
            var animates = types?.Types.Contains(CardType.Creature) == true;
            var subtypeOnly = types is { Types.IsEmpty: true, Supertypes.IsEmpty: true, Subtypes.IsEmpty: false }
                && (types.Subtypes.All(CreatureTypes.IsCreatureType)
                    || ability.Effect.Affects is ZoneSelector lands && SelectsLands(lands.Filter)
                    && types.Subtypes.All(subtype => LandSubtypes.IsLandType(subtype)));
            if (ability.Effect.Affects is not ZoneSelector { Zone: ZoneType.Battlefield }
                || changesType && !animates && !subtypeOnly
                || setsBase > 1 || animates && setsBase == 0 || givesAbilities > setsBase
                || parts.Length != (changesType ? 1 : 0) + setsBase + givesAbilities
                || parts.Any(p => p is LayerPart.PtSet { Formula: not { Power.Fixed: not null, Toughness.Fixed: not null } }))
                throw new NotSupportedException(
                    $"{_card.Name}: a static group can add creature or land subtypes or set a fixed base power and toughness (CR 613.6).");
        }
        else if (!changesLandTypes && parts is not [LayerPart.Color] && (changesPt > 1 || givesAbilities > 1 || changesPt + givesAbilities != parts.Length))
            throw new NotSupportedException(
                $"{_card.Name}: only one power and toughness change and one ability change have a static ability frame yet "
                + "(CR 613.1f, 613.4c, 613.6).");
        // The live service selects objects before applying any 7c parts. A selector or formula reading
        // P/T can depend on another 7c change and must wait for the layer engine (#4592, CR 613.8).
        var filter = ability.Effect.Affects switch
        {
            SourceSelector source => source.Filter,
            AttachedToSelector attached => attached.Filter,
            ZoneSelector { Zone: ZoneType.Battlefield } permanents => permanents.Filter,
            _ => null,
        };
        if (filter is null || !LiveDefinition.SupportsStatic(filter))
            throw new NotSupportedException($"{_card.Name}: unsupported static ability selector for the battlefield.");
        const CharacteristicSet pt = CharacteristicSet.Power | CharacteristicSet.Toughness;
        if ((filter.Reads & pt) != 0 || parts.Any(part => (part.Reads & pt) != 0))
            throw new NotSupportedException($"{_card.Name}: a layer 7c dependency has no frame yet (CR 613.8, #4592).");
        if (transformsAttachment && changesType && (filter.Reads & (CharacteristicSet.Types | CharacteristicSet.Subtypes
            | CharacteristicSet.Supertypes | CharacteristicSet.Colors)) != 0)
            throw new NotSupportedException($"{_card.Name}: a linked attachment cannot select its own transformed type (CR 613.8).");
        if ((changesType || setsBase > 0) && (filter.Reads & CharacteristicSet.Abilities) != 0)
            throw new NotSupportedException($"{_card.Name}: a group changing types or base size cannot read abilities (CR 613.8).");
        if (givesAbilities > 0)
        {
            var animatesGroup = changesType && !onItself;
            // The permanents a group or an attachment names each get their own ability (CR 611.3a, 613.1f).
            var grantsToOthers = !changesType && !onItself
                && ability.Effect.Affects is ZoneSelector { Zone: ZoneType.Battlefield } or AttachedToSelector;
            // A group "with flying" that is itself given flying re-enters the layer pass (CR 613.8, #3890).
            if ((filter.Reads & CharacteristicSet.Abilities) != 0)
                throw new NotSupportedException(
                    $"{_card.Name}: a selector that reads abilities has no frame for an ability change yet (CR 613.8, #3890).");
            foreach (LayerPart.Abilities part in parts.Where(p => p is LayerPart.Abilities))
            {
                if (transformsAttachment && part.Change is AbilityChange.RemoveAllAbilities or AbilityChange.RemoveKeywordAbility
                    || !onItself && !changesType && setsBase > 0 && part.Change is AbilityChange.RemoveAllAbilities)
                    continue;
                if (part.Change is not AbilityChange.AddAbilities add
                    || add.Added.Any(a => !IsMarker(a) && !(animatesGroup && IsCombatDraw(a))
                        && !(grantsToOthers && (a is TriggeredAbilityDef or NoMaximumHandSizeDef
                            || a is ActivatedAbilityDef activation && QuotedAbility.IsBattlefieldActivation(activation)))
                        && !(!changesType && (grantsToOthers || onItself)
                            && (IsTypedStaticGrant(a) || IsGrantableTriggeredKeyword(a)))
                        && !(onItself && (changesType ? a is ActivatedAbilityDef : a is TriggeredAbilityDef)))
                    || add.Added.Count(a => a is TriggeredAbilityDef or ActivatedAbilityDef or NoMaximumHandSizeDef) >
                        (grantsToOthers && ability.Effect.Affects is AttachedToSelector ? 2 : 1)
                    || add.Added.Count(a => a is TriggeredAbilityDef) > 1
                    || add.Added.Any(a => a is TriggeredAbilityDef { NamesGranter: true })
                        && add.Added.Count(a => a is TriggeredAbilityDef or ActivatedAbilityDef or NoMaximumHandSizeDef
                            || IsGrantableTriggeredKeyword(a) || IsTypedStaticGrant(a)) > 1)
                    throw new NotSupportedException(
                        animatesGroup
                            ? $"{_card.Name}: a static animation can grant keyword markers and one fixed combat-damage draw trigger (CR 613.1f)."
                            : $"{_card.Name}: only a supported keyword or protection, one quoted trigger or activation has a static ability frame here "
                                + "(CR 613.1f, #3842).");
            }
        }
        foreach (LayerPart.PtModify part in parts.Where(p => p is LayerPart.PtModify))
            if (!SupportsPt(part.Delta.Power) || !SupportsPt(part.Delta.Toughness))
                throw new NotSupportedException($"{_card.Name}: this quantity has no static power and toughness frame yet.");
        return changesType ? Layer.Type : changesColor ? Layer.Color
            : setsBase > 0 ? givesAbilities > 0 ? Layer.Abilities : Layer.PT_SetBase
            : changesPt > 0 ? Layer.PT_Modify : Layer.Abilities;

        // CR 205.3i. A land subtype can only be granted to a group constrained to lands.
        static bool SelectsLands(ObjectFilter filter) => filter switch
        {
            ObjectFilter.HasCardType { Type: CardType.Land } => true,
            ObjectFilter.And(var left, var right) => SelectsLands(left) || SelectsLands(right),
            ObjectFilter.Or(var left, var right) => SelectsLands(left) && SelectsLands(right),
            _ => false,
        };

        // A counted noun asks nothing of layer 7 (CountNoun), so a layer 7c bonus may read it (CR 613.8a).
        static bool SupportsPt(Quantity? quantity) =>
            quantity is null or { Fixed: not null } or Quantity.GreatestCommanderManaValueOfYou
                or Quantity.LifeOfYou
            || quantity is Quantity.Product(var each, _) && SupportsPt(each)
            || quantity is Quantity.AtLeastZero(var clamped) && SupportsPt(clamped)
            || quantity is Quantity.GreatestManaValueOf { Selector: ZoneSelector { Zone: Zones.ZoneType.Battlefield or Zones.ZoneType.Graveyard } maximum }
                && LiveDefinition.SupportsStatic(maximum.Filter)
            || quantity is Quantity.TotalManaValueOf { Selector: ZoneSelector { Zone: Zones.ZoneType.Battlefield } total }
                && LiveDefinition.SupportsStatic(total.Filter)
            || quantity is not null && CardText.Families.CountNoun.Print(quantity, plural: false) is not null
            || quantity is Quantity.CountOf
            {
                Selector: ZoneSelector
                {
                    Zone: ZoneType.Battlefield,
                    Filter: ObjectFilter.And(ObjectFilter.HasCardSubtype(var subtype), ObjectFilter.ControlledByYou),
                } counted,
            } && CreatureTypes.IsCreatureType(subtype) && counted == Selector.Permanents(counted.Filter);

        static bool IsMarker(AbilityDef ability) => ability is AbilityDef.Keyword { Value: null } keyword
            && GrantedAbility.WorksFromItsMarker(keyword.Name);

        static bool IsCombatDraw(AbilityDef ability) => ability is TriggeredAbilityDef
        {
            When: TriggerDef.CombatDamageSelf, Effect: EffectDef.Draw { Count: QuantityDef.Fixed { Value: > 0 } },
            If: null, Targets.Count: 0, Word: null,
        } frame && (!frame.Optional || frame.CanOfferOptionalDraw);
    }

    // CR 613.1f. Each granted trigger is registered for its own bearer. Flanking is counted
    // from the live markers when the blocker is declared (CR 702.25b).
    private static bool IsGrantableTriggeredKeyword(AbilityDef ability) =>
        ability is AbilityDef.Keyword { Name: Evolve.Keyword, Value: null }
        || ability is AbilityDef.Keyword { Value: null } keyword
            && KeywordGrants.Has(CardText.Families.SliceInfo.Sentence(keyword.Name), KeywordGrants.Use.Static);

    // Ward and protection need their own ability objects on the bearer.
    private static bool IsTypedStaticGrant(AbilityDef ability) => ability is ProtectionGrantDef
        or AbilityDef.Keyword { Name: PrintedManaWardDef.WardKeyword, Value: > 0 };

    // Registers the effects together and removes them together, each needing the ability when one is given.
    private Func<Action> Effects(Func<Permanent, IReadOnlyList<ContinuousEffect>> build, IAbility? requirement,
        Func<Permanent, IAbility, Action>? register = null)
    {
        var service = _effects ?? Build.Services.Effects;
        return () =>
        {
            var source = (Permanent)Card;
            var effects = build(source);
            using var change = Majik.Core.Primitives.Fx.ChangeTogether(service);
            foreach (var effect in effects)
            {
                if (requirement is not null) effect.RequiredAbility = (_card, requirement);
                service.Register(effect);
            }
            var removeRegistration = register?.Invoke(source, requirement!);
            return () =>
            {
                removeRegistration?.Invoke();
                using var removal = service.ChangeTogether();
                foreach (var effect in effects) service.Unregister(effect);
            };
        };
    }

    internal void WhileOnBattlefield(Func<Action> register, FrameDef? frame = null, bool inASection = false) =>
        WhileInZone(ZoneType.Battlefield, register, frame, inASection);

    // CR 113.6b, 611.3a. Static effects and permissions follow the same face as abilities on the card.
    private void WhileInZone(ZoneType zone, Func<Action> register, FrameDef? frame = null, bool inASection = false)
    {
        if (!inASection) RefuseInASection();
        if (_host is null) _card.InstallBattlefieldRegistration(new Cards.BattlefieldRegistrations.Entry(register, FaceOrdinal)
        { PrintedFrame = frame, Zone = zone });
        else _host.WhileInZone(zone, register);
    }
}
