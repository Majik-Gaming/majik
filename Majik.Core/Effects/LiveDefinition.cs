using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// #4588 — the data of a definition read from the live game, for the legacy
/// service, which applies a <see cref="ContinuousEffectDef"/> until the game's
/// reads switch to the layer engine (step 6.10, #4592); this file goes with the
/// service. The engine's own reading is on the kinds themselves and reads no
/// game. A kind with no case here, a function among them, is refused.
/// </summary>
internal static partial class LiveDefinition
{
    /// <summary>Whether <paramref name="selector"/> picks <paramref name="permanent"/>.</summary>
    public static bool Picks(Selector selector, in LiveScope scope, Permanent permanent,
        DeclarationAnswers.Counts? counts = null) => selector switch
    {
        SourceSelector source => ReferenceEquals(permanent, scope.Source) && MatchesCard(source.Filter, scope, permanent, counts),
        AttachedToSelector attached =>
            ReferenceEquals(scope.HostOfSource, permanent) && Matches(attached.Filter, scope, permanent),
        ZoneSelector zone => permanent.Zone == zone.Zone && Matches(zone.Filter, scope, permanent),
        _ => throw Refused(selector),
    };

    /// <summary>Whether a condition asks only what its "you" controls, so that one reading of those permanents answers it
    /// for every creature that carries it (<see cref="DeclarationAnswers"/>): nothing of the creature itself but
    /// "another" (CR 109.5).</summary>
    public static bool AsksOnlyWhatYouControl(ObjectFilter filter, bool allowOther = true) => filter switch
    {
        ObjectFilter.YouControlOne f => ReadsNoSource(f.Matching) || allowOther && LeavesTheSourceOut(f.Matching),
        ObjectFilter.YouControlSeveral f => ReadsNoSource(f.Matching),
        ObjectFilter.And f => AsksOnlyWhatYouControl(f.A, allowOther) && AsksOnlyWhatYouControl(f.B, allowOther),
        ObjectFilter.Or f => AsksOnlyWhatYouControl(f.A, allowOther) && AsksOnlyWhatYouControl(f.B, allowOther),
        ObjectFilter.Not f => AsksOnlyWhatYouControl(f.A, allowOther),
        _ => false,
    };

    /// <summary>Whether a filter is "another" and, with it, only what reads nothing of the source: "another Giant". An
    /// "other" under an "or" or a "not" is not that.</summary>
    public static bool LeavesTheSourceOut(ObjectFilter filter) => filter switch
    {
        ObjectFilter.NotTheSource => true,
        ObjectFilter.And f => LeavesTheSourceOut(f.A) && (LeavesTheSourceOut(f.B) || ReadsNoSource(f.B))
            || ReadsNoSource(f.A) && LeavesTheSourceOut(f.B),
        _ => false,
    };

    /// <summary>Whether a filter asks something of the source itself beyond "another": not a kind that reads nothing of it, and
    /// not "another" with only such kinds (#6301).</summary>
    public static bool ReadsTheSource(ObjectFilter filter) => !ReadsNoSource(filter) && !LeavesTheSourceOut(filter);

    /// <summary>Whether a filter can be read where there is no source object at all, only a player: it reads nothing of a
    /// source, not even that an object is "another".</summary>
    public static bool NeedsNoSource(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And f => NeedsNoSource(f.A) && NeedsNoSource(f.B),
        ObjectFilter.Or f => NeedsNoSource(f.A) && NeedsNoSource(f.B),
        ObjectFilter.Not f => NeedsNoSource(f.A),
        ObjectFilter.WithAttached f => NeedsNoSource(f.Attachment),
        ObjectFilter.IsCommander or ObjectFilter.OwnedByTheController or ObjectFilter.ControlledByYou
            or ObjectFilter.ControlledByAnOpponent => true,
        _ => ReadsNoSource(filter),
    };

    /// <summary>The same of a number; a part that is no number asks nothing.</summary>
    public static bool NeedsNoSource(Quantity? quantity) => quantity switch
    {
        null or Quantity.Constant or Quantity.LifeOfYou or Quantity.PartyOfYou => true,
        Quantity.CountOf { Selector: ZoneSelector zone } => NeedsNoSource(zone.Filter),
        Quantity.CardTypesOf { Selector: ZoneSelector zone } => NeedsNoSource(zone.Filter),
        Quantity.ManaValuesOf { Selector: ZoneSelector zone } => NeedsNoSource(zone.Filter),
        Quantity.DistinctOf { Selector: ZoneSelector zone } => NeedsNoSource(zone.Filter),
        Quantity.BasicLandTypesOf { Selector: ZoneSelector zone } => NeedsNoSource(zone.Filter),
        Quantity.GreatestPowerOf { Selector: ZoneSelector zone } => NeedsNoSource(zone.Filter),
        Quantity.GreatestManaValueOf { Selector: ZoneSelector zone } => NeedsNoSource(zone.Filter),
        Quantity.TotalManaValueOf { Selector: ZoneSelector zone } => NeedsNoSource(zone.Filter),
        Quantity.AtLeastZero q => NeedsNoSource(q.A),
        Quantity.Sum q => NeedsNoSource(q.A) && NeedsNoSource(q.B),
        Quantity.Product q => NeedsNoSource(q.A),
        Quantity.Negated q => NeedsNoSource(q.A),
        _ => false,
    };

    // Whether what a filter says of an object is the same whichever effect's source is asking. A kind not listed here is
    // taken to read the source.
    internal static bool ReadsNoSource(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And f => ReadsNoSource(f.A) && ReadsNoSource(f.B),
        ObjectFilter.Or f => ReadsNoSource(f.A) && ReadsNoSource(f.B),
        ObjectFilter.Not f => ReadsNoSource(f.A),
        ObjectFilter.WithAttached f => ReadsNoSource(f.Attachment),
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype or ObjectFilter.IsHistoricObject
            or ObjectFilter.HasColor or ObjectFilter.WithKeyword or ObjectFilter.PermanentManaValue or ObjectFilter.CardManaValue
            or ObjectFilter.PowerCompared or ObjectFilter.ToughnessCompared or ObjectFilter.PowerEqualsToughness or ObjectFilter.BaseSize
            or ObjectFilter.ColorsCounted
            or ObjectFilter.YouControlTotalPowerAtLeast or ObjectFilter.ControlsGreatest
            or ObjectFilter.ExactPt or ObjectFilter.WithCounters or ObjectFilter.IsAToken or ObjectFilter.IsTappedNow
            or ObjectFilter.IsMonstrous or ObjectFilter.IsModified or ObjectFilter.IsTransformed or ObjectFilter.IsSuspected
            or ObjectFilter.PricePaidWas or ObjectFilter.IsAttackingNow or ObjectFilter.EnteredThisTurn or ObjectFilter.Blocking or ObjectFilter.IsBlockedNow or ObjectFilter.HasName => true,
        _ => false,
    };

    /// <summary>Whether the filter can be used in a game rule that also reads projected characteristics.</summary>
    public static bool Supports(ObjectFilter? filter, bool inAttackRule = false) =>
        Supports(filter, inAttackRule, liveOnlyConditions: false);

    internal static bool SupportsStatic(ObjectFilter filter) =>
        Supports(filter, inAttackRule: false, liveOnlyConditions: false, staticPlayerFacts: true);

    /// <summary>Whether a live activation can evaluate the whole condition before paying any costs.</summary>
    internal static bool SupportsActivationCondition(ObjectFilter filter) =>
        Supports(filter, inAttackRule: false, liveOnlyConditions: true);

    private static bool Supports(ObjectFilter? filter, bool inAttackRule, bool liveOnlyConditions, bool staticPlayerFacts = false) => filter switch
    {
        ObjectFilter.And f => Supports(f.A, inAttackRule, liveOnlyConditions, staticPlayerFacts)
            && Supports(f.B, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.Or f => Supports(f.A, inAttackRule, liveOnlyConditions, staticPlayerFacts)
            && Supports(f.B, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.Not f => Supports(f.A, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.WithAttached f => Supports(f.Attachment, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.AttachedToMatching f => Supports(f.Host, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.ReadAsController f => Supports(f.Condition, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.SourceMatches f => Supports(f.Condition, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.ExiledWithIt f => Supports(f.Card, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.YouControlOne f => Supports(f.Matching, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.YouControlSeveral f => Supports(f.Matching, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.AnyOnTheBattlefield f => Supports(f.Matching, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.ReadAs f => (f.Who != PlayerRef.DefendingPlayer || inAttackRule)
            && Supports(f.Condition, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.GraveyardQuantity count => Supports(count.Condition.Cards.Filter, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.AnyOpponentWith f => liveOnlyConditions && Supports(f.Condition, inAttackRule, liveOnlyConditions, staticPlayerFacts),
        ObjectFilter.TurnCountAtLeast turn => liveOnlyConditions || staticPlayerFacts && turn.CanProject,
        ObjectFilter.PlayerCount count => staticPlayerFacts && !count.Condition.AsksTheEventObject,
        ObjectFilter.ControlsGreatest or ObjectFilter.LiveLifeGainedAtLeast => liveOnlyConditions,
        ObjectFilter.ControlsMoreThanCombatOpponent or ObjectFilter.ControlsMostPermanents
            or ObjectFilter.ControlsCreaturesOfOneType => inAttackRule,
        ObjectFilter.DeclarationBattlefieldCount f => staticPlayerFacts && SupportsStatic(f.Matching),
        ObjectFilter.BaseSize => !staticPlayerFacts,
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype or ObjectFilter.IsHistoricObject
            or ObjectFilter.SourceIsAttached or ObjectFilter.IsAttachedToTheSource or ObjectFilter.UnspentManaBelow
            or ObjectFilter.DevotionBelow or ObjectFilter.HasColor or ObjectFilter.WithKeyword or ObjectFilter.PowerCompared
            or ObjectFilter.PermanentManaValue or ObjectFilter.CardManaValue or ObjectFilter.ToughnessCompared
            or ObjectFilter.PowerEqualsToughness or ObjectFilter.ColorsCounted
            or ObjectFilter.YouControlTotalPowerAtLeast or ObjectFilter.LowerPowerThanSource or ObjectFilter.HigherPowerThanSource
            or ObjectFilter.ControlledByYou or ObjectFilter.ControlledByAnOpponent or ObjectFilter.NotTheSource or ObjectFilter.HasChosenCreatureType
            or ObjectFilter.HasChosenColor
            or ObjectFilter.IsAToken or ObjectFilter.IsTappedNow or ObjectFilter.IsMonstrous or ObjectFilter.IsAttackingNow
            or ObjectFilter.PricePaidWas or ObjectFilter.IsModified or ObjectFilter.IsTransformed or ObjectFilter.IsSuspected
            or ObjectFilter.EnteredThisTurn or ObjectFilter.Blocking
            or ObjectFilter.IsBlockedNow or ObjectFilter.HasName or ObjectFilter.SharesTheSourcesName
            or ObjectFilter.IsAttackingAlone or ObjectFilter.BlocksSource or ObjectFilter.IsCommander or ObjectFilter.ExactPt
            or ObjectFilter.InYourTurn or ObjectFilter.InAnotherTurn or ObjectFilter.NoSpellCastByYouThisTurn or ObjectFilter.OwnedByTheController
            or ObjectFilter.SourceCounters or ObjectFilter.WithCounters or ObjectFilter.IsTheAttachedHost
            or ObjectFilter.SharesTypeWithHost or ObjectFilter.YouAreAtMaxSpeed
            or ObjectFilter.YouHavePoison or ObjectFilter.YouHoldTheCrown or ObjectFilter.YouHoldTheBlessing
            or ObjectFilter.YouCompletedDungeon or ObjectFilter.YouHoldInitiative
            or ObjectFilter.NonlandEntriesForYou => true,
        _ => false,
    };

    internal static bool ReadsDefendingPlayer(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And f => ReadsDefendingPlayer(f.A) || ReadsDefendingPlayer(f.B),
        ObjectFilter.Or f => ReadsDefendingPlayer(f.A) || ReadsDefendingPlayer(f.B),
        ObjectFilter.Not f => ReadsDefendingPlayer(f.A),
        ObjectFilter.WithAttached f => ReadsDefendingPlayer(f.Attachment),
        ObjectFilter.YouControlOne f => ReadsDefendingPlayer(f.Matching),
        ObjectFilter.YouControlSeveral f => ReadsDefendingPlayer(f.Matching),
        ObjectFilter.AnyOnTheBattlefield f => ReadsDefendingPlayer(f.Matching),
        ObjectFilter.DeclarationBattlefieldCount f => ReadsDefendingPlayer(f.Matching),
        ObjectFilter.ControlsMoreThanCombatOpponent => true,
        ObjectFilter.ReadAs f => f.Who == PlayerRef.DefendingPlayer || ReadsDefendingPlayer(f.Condition),
        _ => false,
    };

    public static bool Matches(ObjectFilter filter, in LiveScope scope, Card obj) => MatchesCard(filter, scope, obj, null);

    private static bool MatchesCard(ObjectFilter filter, in LiveScope scope, Card obj, DeclarationAnswers.Counts? counts) =>
        obj.IsExiledFaceDown && !ReferenceEquals(scope.ProposedSpell, obj) && !ReferenceEquals(scope.Entering, obj)
            ? filter.MatchesFaceDownExile((scope, obj, counts), static (test, state) =>
                Matches(test, state.scope, state.obj, state.counts))
            : Matches(filter, scope, obj, counts);

    // CR 607.2a: a card the permanent's linked ability exiled that is still there.
    private static bool ExiledWithIt(Permanent holder, ObjectFilter card, in LiveScope scope, DeclarationAnswers.Counts? counts) =>
        LastExiled(holder, card, scope, counts) is not null;

    // CR 607.2a: the last of them that is still there and that the words describe.
    private static Card? LastExiled(Permanent holder, ObjectFilter card, in LiveScope scope,
        DeclarationAnswers.Counts? counts = null)
    {
        var exiled = holder.ExiledWithActiveAbilities();
        for (var i = exiled.Count - 1; i >= 0; i--)
            if (MatchesCard(card, scope, (Card)exiled[i], counts)) return (Card)exiled[i];
        return null;
    }

    private static bool Matches(ObjectFilter filter, in LiveScope scope, Card obj, DeclarationAnswers.Counts? counts) => filter switch
    {
        ObjectFilter.AnyObject => true,
        ObjectFilter.HasCardType f => scope.BeforeTypeLayer
            ? ContinuousEffectsService.SeedHasType(obj, f.Type)
            : LiveRead.HasType(obj, f.Type),
        ObjectFilter.HasCardSubtype f => scope.BeforeTypeLayer
            ? ContinuousEffectsService.SeedHasSubtype(obj, f.Subtype)
            : CurrentCharacteristics.HasSubtype(obj, f.Subtype),
        ObjectFilter.IsHistoricObject => scope.BeforeTypeLayer
            ? HistoricCharacteristics.BeforeTypeLayer(obj)
            : scope.AtDeclaration ? HistoricCharacteristics.AtDeclaration(obj) : HistoricCharacteristics.Matches(obj),
        ObjectFilter.HasCardSupertype f => scope.BeforeTypeLayer
            ? ContinuousEffectsService.SeedHasSupertype(obj, f.Supertype)
            : scope.AtDeclaration ? LiveRead.HasSettledSupertype(obj, f.Supertype) : LiveRead.HasSupertype(obj, f.Supertype),
        ObjectFilter.SourceIsAttached => scope.Source?.AttachedTo is not null,
        ObjectFilter.YouControlOne f => YouControl(f.Matching, 1, scope, counts),
        ObjectFilter.YouControlSeveral f => YouControl(f.Matching, f.Count, scope, counts),
        // CR 109.5, 107.1b: the powers of the creatures you control, through the layers, as they are (a negative one takes from the sum).
        ObjectFilter.YouControlTotalPowerAtLeast f => scope.You is not null && TotalPowerYouControl(scope.You) >= f.AtLeast,
        ObjectFilter.ControlsGreatest f => YouControlGreatest(f.Of, f.By, scope),
        ObjectFilter.YouAreAtMaxSpeed => scope.You is { HasMaxSpeed: true },
        ObjectFilter.YouHavePoison => scope.You is { PoisonCounters: > 0 },
        ObjectFilter.YouHoldTheBlessing => scope.You is { HasCitysBlessing: true },
        ObjectFilter.YouCompletedDungeon => scope.You is { } adventurer && Abilities.DungeonConditions.CompletedAny(adventurer),
        ObjectFilter.YouHoldInitiative => scope.You is { } venturer && Abilities.InitiativeConditions.Holds(venturer),
        ObjectFilter.YouHoldTheCrown => scope.You is { } holder && ReferenceEquals(holder.Game?.Monarch, holder),
        // CR 402.3, 119.1, 401.1: the hands, the life totals and the libraries of the players still in the game.
        ObjectFilter.AnyOpponentWith condition => AnyOpponentWith(condition.Condition, scope, obj),
        ObjectFilter.TurnCountAtLeast count => TurnCountMeets(count, scope),
        ObjectFilter.LiveLifeGainedAtLeast life => scope.You is { } recipient && recipient.LifeGainedThisTurn >= life.Minimum,
        ObjectFilter.PlayerCount count => count.Condition.Meets(scope.You, null, scope.Players, scope.ProposedSpell ?? scope.Entering),
        ObjectFilter.GraveyardQuantity count => count.Condition.Meets(scope),
        ObjectFilter.ALibraryIsAtMost f => ALibraryHasAtMost(scope, f.AtMost),
        ObjectFilter.GraveyardArrival f => obj is { Zone: ZoneType.Graveyard, Owner.Game: { } game }
            && game.Services.TurnState.WasPutIntoGraveyardThisTurn(obj.Ref, f.Origin),
        // CR 120.3: what the turn's record says; an opponent who has left the game still counts for what they were dealt (CR 800.4i).
        ObjectFilter.AnOpponentWasDealtAtLeast f => scope.You is { Game: { } game } you
            && game.Services.TurnState.MostDamageDealtToOneOpponent(you) >= f.AtLeast,
        ObjectFilter.ControllerDealtCombatDamage => obj.Controller is { } victim && DealtCombatDamageBySource(victim, scope),
        // CR 508.1: different creatures declared as attackers, in every combat of the turn.
        ObjectFilter.YouDeclaredAtLeastAttackers f => scope.You is { Game: { } game } you
            && game.Services.TurnState.CreaturesDeclaredAsAttackersBy(you) >= f.AtLeast,
        ObjectFilter.AnyOnTheBattlefield f => AnyOnTheBattlefield(f.Matching, scope),
        ObjectFilter.DeclarationBattlefieldCount f => scope is
            { AtDeclaration: true, BeforeTypeLayer: false, Entering: null, ProposedSpell: null, Roster: null, Effects: { } effects }
            && IsBattlefieldTypeFilter(f.Matching)
                ? effects.DeclarationBattlefieldMeets(f, scope)
                : BattlefieldMeets(f, scope),
        ObjectFilter.ControlsMoreThanCombatOpponent f => scope.You is { } ours
            && (scope.CombatOpponent ?? scope.DefendingPlayer) is { } theirs
            && scope.Effects is { } rules
            && rules.DeclarationCount(ours, f.Type) > rules.DeclarationCount(theirs, f.Type),
        ObjectFilter.ControlsMostPermanents f => scope.You is { } player && scope.Effects is { } rules
            && rules.TiedForMostPermanents(player, f.Type),
        ObjectFilter.ControlsCreaturesOfOneType f => scope.You is { } player && scope.Effects is { } rules
            && rules.ControlsCreaturesOfOneType(player, f.Minimum),
        ObjectFilter.ReadAs f => Matches(f.Condition, scope with { You = PlayerFor(f.Who, scope) }, obj, counts),
        ObjectFilter.ExiledWithIt f => obj is Permanent holder && ExiledWithIt(holder, f.Card, scope, counts),
        ObjectFilter.IsAttachedToTheSource => obj is Permanent { AttachedTo: { } host } && ReferenceEquals(host, scope.Source),
        ObjectFilter.UnspentManaBelow f => (long)Evaluate(f.Amount, scope) - (f.Relative == null ? 0 : Evaluate(f.Relative, scope)) < f.Threshold,
        ObjectFilter.DevotionBelow f => Devotion.To(scope.You, f.Colors.AsSpan()) < f.Threshold,
        ObjectFilter.HasColor f => scope.AtDeclaration ? LiveRead.HasSettledColor(obj, f.Color) : LiveRead.Colors(obj).Contains(f.Color),
        ObjectFilter.WithKeyword f => obj is Permanent permanent
            && (scope.AtDeclaration ? LiveRead.HasSettledKeyword(permanent, f.Keyword) : permanent.HasEffectiveKeyword(f.Keyword)),
        ObjectFilter.PermanentManaValue f => obj is Permanent { IsPresentOnBattlefield: true } permanent
            && f.Includes(permanent.GetEffectiveManaValue()),
        // CR 202.3, 202.3e: a card that is no permanent on the battlefield has its printed cost, with X as 0.
        ObjectFilter.CardManaValue f => (obj is Permanent { IsPresentOnBattlefield: true } onBattlefield
            ? onBattlefield.GetEffectiveManaValue() : obj.ManaValueForPrintInspection) <= f.AtMost,
        ObjectFilter.ColorsCounted f => f.Includes(CountColors(obj, scope.AtDeclaration)),
        ObjectFilter.PowerCompared f => obj is Permanent strong && strong.IsEffectivelyCreature() // a noncreature has no power (CR 208.3)
            && f.Includes(strong.GetEffectivePower()),
        ObjectFilter.BaseSize f => obj is Permanent { IsPresentOnBattlefield: true } sized
            && sized.ActiveEffects?.BaseSizeOf(sized) == (f.Power, f.Toughness),
        ObjectFilter.PowerEqualsToughness => obj is Permanent balanced && balanced.IsEffectivelyCreature()
            && balanced.GetEffectivePower() == balanced.GetEffectiveToughness(),
        ObjectFilter.ToughnessCompared f => obj is Permanent tough && tough.IsEffectivelyCreature() // CR 208.3
            && (f.AtLeast ? tough.GetEffectiveToughness() >= f.Value : tough.GetEffectiveToughness() <= f.Value),
        ObjectFilter.LowerPowerThanSource => obj is Permanent candidate && candidate.IsEffectivelyCreature()
            && scope.Source is { } source
            // CR 608.2b, 608.2h: a target's comparison reads the exact source object, even after it leaves.
            && candidate.GetEffectivePower() < (scope.TargetSource is { } named
                ? ObjectViews.CreatureBodyOf(source, named).Power
                : source.IsEffectivelyCreature() ? source.GetEffectivePower() : null),
        ObjectFilter.HigherPowerThanSource => obj is Permanent candidate && candidate.IsEffectivelyCreature()
            && scope.Source is { } greaterSource && greaterSource.IsEffectivelyCreature()
            && candidate.GetEffectivePower() > greaterSource.GetEffectivePower(),
        ObjectFilter.ControlledByAnOpponent when obj.Zone == ZoneType.Graveyard =>
            ObjectFilter.MatchesController(filter, scope.You, obj.Owner),
        ObjectFilter.ControlledByYou or ObjectFilter.ControlledByAnOpponent =>
            ObjectFilter.MatchesController(filter, scope.You, obj.Controller),
        // CR 400.7: a source that left and came back is another object than the one the ability is from.
        ObjectFilter.NotTheSource => scope.SourceHasLeft || !ReferenceEquals(obj, scope.CostSource ?? scope.Source),
        ObjectFilter.IsSuspected => obj is Permanent { IsPresentOnBattlefield: true, IsSuspected: true },
        ObjectFilter.HasChosenCreatureType => (scope.CostSource ?? scope.Source) is { } source
            && CreatureTypes.CurrentSubtypeFor(source) is { } type && CurrentCharacteristics.HasSubtype(obj, type),
        ObjectFilter.HasChosenColor => (scope.CostSource ?? scope.Source) is Permanent { IsPresentOnBattlefield: true } chooser
            && CardData.ColorChoice.CurrentOf(chooser) is { } chosen && LiveRead.Colors(obj).Contains(chosen),
        ObjectFilter.And f => Matches(f.A, scope, obj, counts) && Matches(f.B, scope, obj, counts),
        ObjectFilter.Or f => Matches(f.A, scope, obj, counts) || Matches(f.B, scope, obj, counts),
        ObjectFilter.Not f => !Matches(f.A, scope, obj, counts),
        ObjectFilter.IsAToken => obj is Permanent { IsToken: true },
        ObjectFilter.IsTappedNow => obj is Permanent { IsTapped: true },
        ObjectFilter.IsMonstrous => obj is Permanent { IsPresentOnBattlefield: true, IsMonstrous: true },
        ObjectFilter.PricePaidWas f => obj is Permanent paidFor && paidFor.PricePaid == f.Keyword,
        ObjectFilter.IsTransformed => obj is Permanent transformed && CurrentCharacteristics.IsTransformed(transformed),
        ObjectFilter.IsModified => obj is Permanent modified && CurrentCharacteristics.IsModified(modified),
        ObjectFilter.ReadAsController f => Matches(f.Condition, scope with { You = obj.Controller }, obj, counts: null),
        ObjectFilter.SourceMatches f => SourceMatches(f.Condition, scope),
        ObjectFilter.EnteredThisTurn => obj is Permanent { IsPresentOnBattlefield: true } entrant
            && (entrant.Controller ?? entrant.Owner)?.Game?.Services.TurnState.DidEnterThisTurn(entrant) == true,
        ObjectFilter.IsAttackingNow => obj is Permanent permanent && (ReferenceEquals(permanent, scope.ProposedAttacker) || permanent.IsAttacking()),
        ObjectFilter.Blocking => obj is Permanent blocker && blocker.IsBlocking(),
        ObjectFilter.IsBlockedNow => obj is Permanent blocked && blocked.IsBlocked(),
        ObjectFilter.IsUnblockedNow => obj is Permanent unblocked && unblocked.IsUnblocked(),
        ObjectFilter.HasName f => CardNames.Has(obj, f.Name),
        ObjectFilter.SharesTheSourcesName => CardNames.Current(obj).Shares(scope.NamesOfSource),
        ObjectFilter.AttachedToMatching f => obj is Permanent item
            && (ReferenceEquals(item, scope.Source) ? scope.HostOfSource : item.AttachedTo) is { IsPresentOnBattlefield: true } host
            && Matches(f.Host, scope, host, counts),
        ObjectFilter.WithAttached f => obj is Permanent bearer && (scope.AtDeclaration
            ? CurrentAttachmentsMatch(bearer, f, scope)
            : AttachmentsMatch(bearer.Attachments, f, scope)),
        ObjectFilter.IsAttackingAlone => obj is Permanent attacker && CombatStatus.Of(attacker)?.IsAttackingAlone(attacker) == true,
        ObjectFilter.BlocksSource => obj is Permanent blocker && (scope.TargetSource ?? scope.Source?.Ref) is { } source
            && CombatStatus.Of(blocker)?.IsBlocking(blocker, source) == true,
        ObjectFilter.IsCommander => (obj.Controller ?? obj.Owner)?.Game?.Commanders.IsCommander(obj) == true,
        ObjectFilter.ExactPt f => obj is Permanent creature && creature.IsEffectivelyCreature()
            && creature.GetEffectivePower() == f.Power && creature.GetEffectiveToughness() == f.Toughness,
        ObjectFilter.InYourTurn => scope.Effects?.ActivePlayer is { } active && ReferenceEquals(active, scope.You),
        ObjectFilter.InAnotherTurn => scope.Effects?.ActivePlayer is { } active && !ReferenceEquals(active, scope.You),
        ObjectFilter.NoSpellCastByYouThisTurn => scope.You is { SpellsCastThisTurn: 0 },
        ObjectFilter.NonlandEntriesForYou f => scope.You is { Game: { } seated } entrant
            && seated.Services.TurnState.NonlandEntriesOf(entrant) >= f.AtLeast,
        ObjectFilter.OwnedByTheController => ReferenceEquals(obj.Owner, scope.You),
        ObjectFilter.SourceCounters f => Within(scope.Source?.Counters.Count(f.Kind) ?? 0, f.Min, f.Max),
        ObjectFilter.WithCounters f => obj is Permanent counted
            && (f.Kind is { } kind ? counted.Counters.Count(kind) >= f.AtLeast
                : f.AtLeast == 1 ? counted.Counters.HasAny : counted.Counters.Total >= f.AtLeast),
        ObjectFilter.IsTheAttachedHost => ReferenceEquals(scope.HostOfSource, obj),
        ObjectFilter.SharesTypeWithHost => SharesCreatureTypeWithHost(scope, obj),
        _ => throw Refused(filter),
    };

    /// <summary>Whether <paramref name="player"/> was dealt combat damage this turn by the object the effect in
    /// <paramref name="scope"/> is of (CR 120.3, 510.2, 400.7). The one reading of that memory for definitions.</summary>
    internal static bool DealtCombatDamageBySource(Player player, in LiveScope scope) =>
        player.Game is { } game && (scope.SourceObject ?? scope.Source?.Ref) is { } source
        && game.Services.TurnState.WasDealtDamageBy(player, source, combat: true);

    private static int CountColors(Card obj, bool atDeclaration)
    {
        var colors = 0;
        foreach (var color in ObjectFilter.ColorsCounted.Colors)
            if (atDeclaration ? LiveRead.HasSettledColor(obj, color) : LiveRead.Colors(obj).Contains(color)) colors++;
        return colors;
    }

    private static Player? PlayerFor(PlayerRef who, in LiveScope scope)
    {
        if (who == PlayerRef.DefendingPlayer)
            return scope.DefendingPlayer ?? throw new InvalidOperationException("The defending player requires an attack declaration.");
        if (scope.You?.Ref == who) return scope.You;
        if (scope.You?.Game?.Players is { } players)
        {
            for (var i = 0; i < players.Count; i++)
                if (players[i].Ref == who) return players[i];
            return null;
        }
        foreach (var player in scope.Players)
            if (player.Ref == who) return player;
        return null;
    }

    private static bool AttachmentsMatch(IReadOnlyList<Permanent> attachments, ObjectFilter.WithAttached filter, in LiveScope scope)
    {
        var count = 0;
        for (var i = 0; i < attachments.Count; i++)
        {
            if (!Matches(filter.Attachment, scope, attachments[i])) continue;
            count++;
            if (filter.AtMost is null && count >= filter.AtLeast) return true;
            if (count > filter.AtMost) return false;
        }
        return count >= filter.AtLeast;
    }

    private static bool CurrentAttachmentsMatch(Permanent bearer, ObjectFilter.WithAttached filter, in LiveScope scope)
    {
        var attachments = bearer.LiveState.AttachmentList;
        var count = 0;
        for (var i = 0; i < attachments.Count; i++)
        {
            if (attachments[i].Current is not Permanent { IsPresentOnBattlefield: true } attached
                || !Matches(filter.Attachment, scope, attached)) continue;
            count++;
            if (filter.AtMost is null && count >= filter.AtLeast) return true;
            if (count > filter.AtMost) return false;
        }
        return count >= filter.AtLeast;
    }

    public static int Evaluate(Quantity quantity, in LiveScope scope) => quantity switch
    {
        Quantity.Constant q => q.Value,
        Quantity.CountOf { Selector: ZoneSelector zone } => Count(zone, scope),
        Quantity.GreatestPowerOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } zone } greatest =>
            GreatestPower(zone, scope, toughness: greatest.Toughness) ?? 0,
        Quantity.GreatestManaValueOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } zone } => GreatestManaValue(zone, scope),
        Quantity.GreatestManaValueOf { Selector: ZoneSelector { Zone: ZoneType.Graveyard } zone } =>
            ManaValueInGraveyards(zone, scope),
        Quantity.TotalManaValueOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } zone } =>
            GreatestManaValue(zone, scope, total: true),
        Quantity.AtLeastZero q => Math.Max(0, Evaluate(q.A, scope)),
        Quantity.UnspentMana q => q.Count(scope.You?.ManaPool.Counts ?? default),
        Quantity.LifeOfYou => LifeOf(scope.You),
        Quantity.PartyOfYou => PartySize(scope),
        Quantity.GreatestCommanderManaValueOfYou => GreatestCommanderManaValue(scope.You),
        Quantity.Sum q => Evaluate(q.A, scope) + Evaluate(q.B, scope),
        Quantity.Product q => Evaluate(q.A, scope) * q.Times,
        Quantity.CardTypesOf { Selector: ZoneSelector { Zone: ZoneType.Graveyard } zone } => CardTypesAmong(zone, scope),
        Quantity.ManaValuesOf { Selector: ZoneSelector { Zone: ZoneType.Graveyard } zone } => ManaValuesAmong(zone, scope),
        Quantity.BasicLandTypesOf { Selector: ZoneSelector zone } => BasicLandTypesAmong(zone, scope),
        Quantity.DistinctOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } zone, Measure: Quantity.DistinctMeasure.Name } =>
            DistinctNamesAmong(zone, scope),
        Quantity.DistinctOf { Selector: ZoneSelector { Zone: ZoneType.Battlefield } zone, Measure: Quantity.DistinctMeasure.Color } =>
            ColorsAmong(zone, scope),
        Quantity.Negated q => -Evaluate(q.A, scope),
        Quantity.SourceCounterCount q => scope.Source?.Counters.Count(q.Kind) ?? 0,
        Quantity.OfLastExiled q => scope.Source is { } holder && LastExiled(holder, q.Card, scope) is Permanent { IsExiledFaceDown: false } last
            ? q.Toughness ? last.GetEffectiveToughness() : last.GetEffectivePower() : 0,
        Quantity.BandedByCounters q => q.At(scope.Source?.Counters.Count(q.Kind) ?? 0),
        _ => throw Refused(quantity),
    };

    /// <summary><see cref="Evaluate"/> inside a layer pass (CR 613.4), where the objects of one generation share a count.</summary>
    public static int EvaluateInPass(Quantity quantity, in LiveScope scope) => quantity switch
    {
        Quantity.CountOf { Selector: ZoneSelector zone } => scope.Effects?.SharedCount(quantity, zone, scope) ?? Evaluate(quantity, scope),
        Quantity.CardTypesOf { Selector: ZoneSelector zone } => scope.Effects?.SharedCount(quantity, zone, scope) ?? Evaluate(quantity, scope),
        Quantity.ManaValuesOf { Selector: ZoneSelector zone } => scope.Effects?.SharedCount(quantity, zone, scope) ?? Evaluate(quantity, scope),
        Quantity.DistinctOf { Selector: ZoneSelector zone } => scope.Effects?.SharedCount(quantity, zone, scope) ?? Evaluate(quantity, scope),
        Quantity.BasicLandTypesOf { Selector: ZoneSelector zone } => scope.Effects?.SharedCount(quantity, zone, scope) ?? Evaluate(quantity, scope),
        Quantity.GreatestManaValueOf { Selector: ZoneSelector zone } => scope.Effects?.SharedCount(quantity, zone, scope) ?? Evaluate(quantity, scope),
        Quantity.TotalManaValueOf { Selector: ZoneSelector zone } => scope.Effects?.SharedCount(quantity, zone, scope) ?? Evaluate(quantity, scope),
        Quantity.AtLeastZero q => Math.Max(0, EvaluateInPass(q.A, scope)),
        Quantity.Sum q => EvaluateInPass(q.A, scope) + EvaluateInPass(q.B, scope),
        Quantity.Product q => EvaluateInPass(q.A, scope) * q.Times,
        Quantity.Negated q => -EvaluateInPass(q.A, scope),
        _ => Evaluate(quantity, scope),
    };

    /// <summary>How the group of a count depends on the object that counts.</summary>
    internal enum Sharing
    {
        /// <summary>It reads the source, or a layer that the pass has not settled: each object counts for itself.</summary>
        No,

        /// <summary>One number for every object with the same "you" (CR 109.5).</summary>
        Whole,

        /// <summary>The same, less the source itself when it is one of the group ("other").</summary>
        LessTheSource,
    }

    /// <summary>Whether the objects of one "you" can share the count of <paramref name="filter"/>. A count that reads
    /// layer 6 or 7 is not shared: inside a pass it can meet the object the pass is for (CR 613.8).</summary>
    internal static Sharing SharingOf(ObjectFilter filter) => filter switch
    {
        ObjectFilter.NotTheSource => Sharing.LessTheSource,
        ObjectFilter.And f => (SharingOf(f.A), SharingOf(f.B)) switch
        {
            (Sharing.No, _) or (_, Sharing.No) => Sharing.No,
            (Sharing.Whole, Sharing.Whole) => Sharing.Whole,
            _ => Sharing.LessTheSource,
        },
        ObjectFilter.Or f => SharingOf(f.A) == Sharing.Whole && SharingOf(f.B) == Sharing.Whole ? Sharing.Whole : Sharing.No,
        ObjectFilter.Not f => SharingOf(f.A) == Sharing.Whole ? Sharing.Whole : Sharing.No,
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype or ObjectFilter.IsHistoricObject
            or ObjectFilter.HasColor or ObjectFilter.ControlledByYou or ObjectFilter.ControlledByAnOpponent
            or ObjectFilter.OwnedByTheController or ObjectFilter.IsAToken or ObjectFilter.IsTappedNow
            or ObjectFilter.HasName or ObjectFilter.WithCounters or ObjectFilter.IsModified
            or ObjectFilter.IsTransformed => Sharing.Whole,
        _ => Sharing.No,
    };

    /// <summary><see cref="Evaluate"/> for an effect of <paramref name="source"/>.</summary>
    public static int In(this Quantity quantity, Permanent source) =>
        Evaluate(quantity, new LiveScope(source, source.Controller ?? source.Owner, source.ActiveEffects));

    // CR 700.8. A creature can fill only one role, chosen to maximize the party.
    private static int PartySize(in LiveScope scope)
    {
        if (scope.You is not { } you) return 0;
        var party = new PartyMembership();
        var cards = you.Zones.Battlefield.CardsView;
        for (var i = 0; i < cards.Count; i++)
        {
            if (cards[i] is not Card { IsPresentOnBattlefield: true } card || !LiveRead.HasType(card, CardType.Creature)) continue;
            if (party.Include(CurrentCharacteristics.HasSubtype(card, CardSubtype.Cleric),
                CurrentCharacteristics.HasSubtype(card, CardSubtype.Rogue),
                CurrentCharacteristics.HasSubtype(card, CardSubtype.Warrior),
                CurrentCharacteristics.HasSubtype(card, CardSubtype.Wizard))) return 4;
        }
        return party.Size;
    }

    private static int GreatestCommanderManaValue(Player? you)
    {
        if (you?.Game is not { } game) return 0;
        var greatest = 0;
        foreach (var commander in game.CommanderCardsForEffects(you))
            greatest = Math.Max(greatest, Rules.SpellManaValue.CurrentOf(commander, game.Services.Stack));
        return greatest;
    }

    /// <summary>An ability change to what the legacy working set holds of an
    /// object's abilities (CR 613.1f): its keywords and, for a removal of all of
    /// them, the power and toughness abilities that would apply in layers 7a and
    /// 7c (613.4a, 613.4c).</summary>
    public static void Apply(AbilityChange change, PermanentCharacteristics chars)
    {
        switch (change)
        {
            case AbilityChange.AddAbilities add:
                foreach (var added in add.Added)
                {
                    // The view's other kinds have no place in the working set:
                    // their ability objects are on the permanent (step 9.1).
                    if (added is not AbilityDef.Keyword keyword) continue;
                    // A grant with an attached ability object can already be in the seed.
                    var numberedTrigger = Abilities.KeywordTriggers.RequiresValue(keyword.Name)
                        || BloodthirstReplacement.IsKeyword(keyword.Name);
                    if (numberedTrigger || GrantedAbility.IsCountedByInstance(keyword.Name))
                        chars.Keywords.AddInstance(keyword.Name);
                    else
                        chars.Keywords.Add(keyword.Name);
                    // The seed has the number already while the granted object is on the permanent.
                    // A numbered marker's grant is counted like a trigger's: equal numbers add up (CR 702.164b).
                    if (keyword.Value is { } value && (numberedTrigger || Abilities.KeywordMarkers.IsNumbered(keyword.Name)
                        || !chars.KeywordValues.Contains((keyword.Name, value))))
                        chars.KeywordValues.Add((keyword.Name, value));
                }
                break;
            case AbilityChange.RemoveKeywordAbility remove:
                chars.Keywords.Remove(remove.Keyword);
                if (Abilities.KeywordTriggers.RequiresValue(remove.Keyword) || Abilities.KeywordMarkers.IsNumbered(remove.Keyword)
                    || BloodthirstReplacement.IsKeyword(remove.Keyword))
                    chars.KeywordValues.RemoveAll(k => string.Equals(k.Keyword, remove.Keyword, StringComparison.OrdinalIgnoreCase));
                break;
            case AbilityChange.RemoveAllAbilities:
                chars.ClearKeywords();
                if (chars is not CreatureCharacteristics creature) break;
                creature.CharacteristicPowerToughness = null;
                creature.PowerToughnessModifier = null;
                break;
            default:
                throw Refused(change);
        }
    }

    /// <summary>CR 613.2a, 707.2 — the copiable values replace the object's own,
    /// on the legacy working set.</summary>
    public static void Apply(CopySpec copy, PermanentCharacteristics chars, AbilityOrigin? exceptionsFrom = null)
    {
        var values = copy.Values;
        chars.Names = values.Names;
        chars.ManaCost = values.ManaCost;
        Replace(chars.Types, values.Types);
        Replace(chars.Subtypes, values.Subtypes);
        Replace(chars.Supertypes, values.Supertypes);
        Replace(chars.Colors, values.Colors);
        chars.ClearKeywords();
        // CR 707.2, 707.9a — the copied keywords are the object's own; what the copy
        // effect's exceptions add is added, by the object the effect came from.
        foreach (var keyword in values.Keywords)
            if (!copy.ExceptionKeywords.Contains(keyword, StringComparer.OrdinalIgnoreCase)) chars.Keywords.AddInstance(keyword);
        chars.Keywords.Applying = exceptionsFrom;
        foreach (var keyword in copy.ExceptionKeywords) chars.Keywords.Add(keyword);
        chars.Keywords.Applying = null;
        chars.KeywordValues.AddRange(copy.KeywordValues);
        if (chars is not CreatureCharacteristics creature) return;
        creature.Power = values.Power ?? 0;
        creature.Toughness = values.Toughness ?? 0;
        creature.CharacteristicPowerToughness = copy.DefinedPowerToughness;
        creature.PowerToughnessModifier = copy.PowerToughnessModifier;
    }

    private static void Replace<T>(ISet<T> set, IEnumerable<T> values)
    {
        set.Clear();
        set.UnionWith(values);
    }

    /// <summary>A change to the type line (CR 613.1d), on the legacy working set.
    /// A new land type takes the land's abilities too (CR 305.7): its keywords leave the set here,
    /// and a later grant adds its own again; the ability objects are the permanent's list's business.</summary>
    /// <param name="source">The effect's source, for a change that reads what it exiled.</param>
    public static void Apply(TypeChange change, PermanentCharacteristics chars, Permanent? source = null)
    {
        switch (change)
        {
            case TypeChange.LastExiledCreatureTypes linked when source is not null:
                if (LastExiled(source, linked.Card, new LiveScope(source, source.Controller, null)) is not { IsExiledFaceDown: false } last)
                    break;
                chars.Subtypes.ExceptWith(CreatureTypes.AllSubtypes);
                chars.Subtypes.UnionWith(CurrentCharacteristics.Subtypes(last).Where(CreatureTypes.IsCreatureType));
                chars.Subtypes.Add(linked.Keeps);
                break;
            case TypeChange.AddTypes add:
                chars.Types.UnionWith(add.Types);
                // At once, not by doubling: "all creature types" adds about 300 (CR 205.3m).
                chars.Subtypes.EnsureCapacity(add.Subtypes.Length);
                chars.Subtypes.UnionWith(add.Subtypes);
                chars.Supertypes.UnionWith(add.Supertypes);
                break;
            case TypeChange.RemoveTypes remove:
                chars.Types.ExceptWith(remove.Types);
                chars.Subtypes.ExceptWith(remove.Subtypes);
                chars.Supertypes.ExceptWith(remove.Supertypes);
                break;
            case TypeChange.CreatureForm form:
                chars.Types.Clear();
                chars.Types.Add(CardType.Creature);
                if (form.KeepsArtifact)
                {
                    chars.Types.Add(CardType.Artifact);
                    chars.Subtypes.IntersectWith(ArtifactSubtypes.All);
                }
                else chars.Subtypes.Clear();
                chars.Subtypes.Add(form.Subtype);
                break;
            case TypeChange.SetLandSubtypes land:
                chars.Subtypes.RemoveWhere(LandSubtypes.IsLandType);
                chars.Subtypes.UnionWith(land.LandTypes);
                chars.ClearKeywords();
                break;
            default:
                throw Refused(change);
        }
    }

    /// <summary>A change of colours (CR 613.1e, 105.3), on the legacy working set.</summary>
    public static void Apply(ColorChange change, PermanentCharacteristics chars)
    {
        switch (change)
        {
            case ColorChange.SetColors set:
                chars.Colors.Clear();
                chars.Colors.UnionWith(set.Colors);
                break;
            case ColorChange.AddColors add:
                chars.Colors.UnionWith(add.Colors);
                break;
            default:
                throw Refused(change);
        }
    }

    /// <summary>The number of objects of the live game <paramref name="selector"/> picks.</summary>
    private static int Count(ZoneSelector selector, in LiveScope scope)
    {
        var battlefield = selector.Zone == ZoneType.Battlefield;
        var count = battlefield && scope.Entering is { } entering
            && Matches(selector.Filter, scope, entering) ? 1 : 0;
        // "Attached to it" is asked first: it needs no layer, and few objects pass it.
        var worn = selector.Filter is ObjectFilter.And { B: ObjectFilter.IsAttachedToTheSource };
        // Check a count-specific name only at this graveyard read. The card keeps its actual name for every other query.
        var (name, otherQuality) = selector.Zone == ZoneType.Graveyard && !scope.CountingSpell.IsEmpty
            ? selector.Filter switch
            {
                ObjectFilter.HasName literal => (literal.Name, ObjectFilter.Any),
                ObjectFilter.And(var quality, ObjectFilter.HasName literal) => (literal.Name, quality),
                _ => (null, ObjectFilter.Any),
            } : (null, ObjectFilter.Any);
        foreach (var player in scope.Players)
        {
            var cards = player.Zones.GetZone(selector.Zone).CardsView;
            for (var i = 0; i < cards.Count; i++)
                if (cards[i] is Card card && (selector.Zone != ZoneType.Graveyard || card is not Permanent { IsToken: true })
                    && (!battlefield || card is Permanent { IsPresentOnBattlefield: true })
                    && (!worn || Matches(ObjectFilter.AttachedToSource, scope, card))
                    && !ReferenceEquals(card, scope.ProposedSpell) && !ReferenceEquals(card, scope.Entering)
                    && (Matches(selector.Filter, scope, card) || name is not null && Matches(otherQuality, scope, card)
                        && CountAsNamedCardDef.Contribution.Counts(card, name, scope.CountingSpell))) count++;
        }
        return count;
    }

    // CR 201.2a, 201.2b: how many of the selected permanents have different current names.
    private static int DistinctNamesAmong(ZoneSelector selector, in LiveScope scope)
    {
        var names = new ObjectNames.DistinctCount();
        if (scope.Entering is { } entering && Matches(selector.Filter, scope, entering))
            names.Include(CardNames.Current(entering));
        foreach (var player in scope.Players)
        {
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
                if (cards[i] is Card card && !ReferenceEquals(card, scope.ProposedSpell) && !ReferenceEquals(card, scope.Entering)
                    && Matches(selector.Filter, scope, card))
                    names.Include(CardNames.Current(card));
        }
        return names.Value;
    }

    // CR 105.2, 613.1e: distinct colors of the permanents after the color layer.
    private static int ColorsAmong(ZoneSelector selector, in LiveScope scope)
    {
        uint colors = 0;
        foreach (var player in scope.Players)
        {
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
                if (cards[i] is Permanent { IsPresentOnBattlefield: true } card && Picks(selector, scope, card))
                    foreach (var color in LiveRead.Colors(card)) colors |= Quantity.ColorBit(color);
        }
        if (scope.Entering is { } entering && Matches(selector.Filter, scope, entering))
            foreach (var color in LiveRead.Colors(entering)) colors |= Quantity.ColorBit(color);
        return System.Numerics.BitOperations.PopCount(colors);
    }

    private static int ManaValueInGraveyards(ZoneSelector selector, in LiveScope scope)
    {
        var greatest = 0;
        foreach (var player in scope.Players)
        {
            var cards = player.Zones.Graveyard.CardsView;
            for (var i = 0; i < cards.Count; i++)
                if (GraveyardCardMatches(cards[i], selector.Filter, scope) is { } card)
                    greatest = Math.Max(greatest, CurrentCharacteristics.ManaValue(card));
        }
        return greatest;
    }

    // CR 205.2a: the different card types of the objects picked.
    private static int CardTypesAmong(ZoneSelector selector, in LiveScope scope)
    {
        uint types = 0;
        foreach (var player in scope.Players)
        {
            var cards = player.Zones.GetZone(selector.Zone).CardsView;
            for (var i = 0; i < cards.Count; i++)
                if (GraveyardCardMatches(cards[i], selector.Filter, scope) is { } card)
                    types |= CardTypeRules.Mask(CurrentCharacteristics.Types(card));
        }
        return System.Numerics.BitOperations.PopCount(types);
    }

    private static int ManaValuesAmong(ZoneSelector selector, in LiveScope scope)
    {
        var seen = new Quantity.ManaValueCount();
        foreach (var player in scope.Players)
        {
            var cards = player.Zones.Graveyard.CardsView;
            for (var i = 0; i < cards.Count; i++)
                if (GraveyardCardMatches(cards[i], selector.Filter, scope) is { } card)
                    seen.Include(CurrentCharacteristics.ManaValue(card));
        }
        return seen.Value;
    }

    private static Card? GraveyardCardMatches(ICard entry, ObjectFilter filter, in LiveScope scope) =>
        entry is Card card && card is not Permanent { IsToken: true } && !ReferenceEquals(card, scope.ProposedSpell)
        && !ReferenceEquals(card, scope.Entering) && Matches(filter, scope, card) ? card : null;

    // CR 305.6: the five basic land types, each counted once.
    private static int BasicLandTypesAmong(ZoneSelector selector, in LiveScope scope)
    {
        var seen = 0;
        foreach (var player in scope.Players)
        {
            var cards = player.Zones.GetZone(selector.Zone).CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Card { IsExiledFaceDown: false } card || !Matches(selector.Filter, scope, card)) continue;
                var bit = 1;
                foreach (var type in BasicLandManaColors.Types)
                {
                    if (CurrentCharacteristics.HasSubtype(card, type)) seen |= bit;
                    bit <<= 1;
                }
            }
        }
        return System.Numerics.BitOperations.PopCount((uint)seen);
    }

    // CR 107.1b: signed values, so that no permanent of the type differs from one whose value is zero or less. Mana value is the
    // permanent's (CR 202.3), power and toughness are those through the layers (CR 613.4).
    private static bool YouControlGreatest(CardType of, GreatestMeasure by, in LiveScope scope)
    {
        if (scope.You is not { } you) return false;
        int? yours = null, greatest = null;
        // The live players provider copies the seats. Read the game's stable list directly, as in AnyOnTheBattlefield.
        if (you.Game?.Players is { } seated)
        {
            for (var i = 0; i < seated.Count; i++) Include(seated[i]);
        }
        else
        {
            foreach (var player in scope.Players) Include(player);
        }
        return yours is not null && yours == greatest;

        void Include(Player player)
        {
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Permanent card
                    || !(of == CardType.Creature ? card.IsEffectivelyCreature() : LiveRead.HasType(card, of)))
                    continue;
                var value = by switch
                {
                    GreatestMeasure.Power => card.GetEffectivePower(),
                    GreatestMeasure.Toughness => card.GetEffectiveToughness(),
                    _ => card.GetEffectiveManaValue(),
                };
                if (greatest is null || value > greatest) greatest = value;
                if (ReferenceEquals(player, you) && (yours is null || value > yours)) yours = value;
            }
        }
    }

    // CR 107.1b, 107.2, 208.3: compare signed effective powers and distinguish a zero-power creature from an empty group.
    internal static int? GreatestPower(ZoneSelector selector, in LiveScope scope, IReadOnlySet<ICard>? unavailable = null,
        bool toughness = false)
    {
        int? greatest = null;
        foreach (var player in scope.Players)
        {
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not Permanent card || unavailable?.Contains(card) == true
                    || !card.IsEffectivelyCreature() || !Picks(selector, scope, card))
                    continue;
                var power = toughness ? card.GetEffectiveToughness() : card.GetEffectivePower();
                greatest = greatest is { } previous ? Math.Max(previous, power) : power;
            }
        }
        return greatest;
    }

    internal static int GreatestManaValue(ZoneSelector selector, in LiveScope scope, IReadOnlySet<ICard>? unavailable = null,
        bool total = false)
    {
        var value = scope.Entering is { } entering && Matches(selector.Filter, scope, entering)
            ? CurrentCharacteristics.ManaValue(entering) : 0;
        foreach (var player in scope.Players)
        {
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
                if (cards[i] is Permanent { IsPresentOnBattlefield: true } card && unavailable?.Contains(card) != true
                    && !ReferenceEquals(card, scope.Entering) && Picks(selector, scope, card))
                    value = total ? value + card.GetEffectiveManaValue() : Math.Max(value, card.GetEffectiveManaValue());
        }
        return value;
    }

    // CR 109.5: "you control" is the battlefield list of the player, which holds the permanents they control now.
    private static bool AnyOpponentWith(ObjectFilter condition, in LiveScope scope, Card subject)
    {
        if (scope.You is not { Game.Players: { } players } you) return false;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (player.IsInGame && ContextOpponents.AreOpposed(you, player)
                && Matches(condition, scope with { You = player }, subject)) return true;
        }
        return false;
    }

    private static bool YouControl(ObjectFilter matching, int atLeast, in LiveScope scope, DeclarationAnswers.Counts? counts) =>
        scope.You is not null
        && (counts is not null ? counts.CountControlled(matching, atLeast, scope)
            : scope is { InCharacteristicSelector: true, BeforeTypeLayer: false, Effects: { } effects }
                && IsBattlefieldTypeFilter(matching)
                ? effects.CountControlledTypes(matching, atLeast, scope)
                : CountControlled(matching, atLeast, scope, out _)) >= atLeast;

    // The creatures "you" control now (CR 109.5), each with its power through the layers (CR 613.4); a noncreature has none (CR 208.3).
    private static long TotalPowerYouControl(Player you)
    {
        long total = 0;
        var cards = you.Zones.Battlefield.CardsView;
        for (var i = 0; i < cards.Count; i++)
            if (cards[i] is Permanent permanent && permanent.IsEffectivelyCreature()) total += permanent.GetEffectivePower();
        return total;
    }

    /// <summary>How many permanents "you" control match, counted no further than <paramref name="cap"/>, and the first
    /// of them.</summary>
    public static int CountControlled(ObjectFilter matching, int cap, in LiveScope scope, out Card? first)
    {
        first = null;
        if (scope.You is not { } you) return 0;
        var cards = you.Zones.Battlefield.CardsView;
        var found = 0;
        var work = scope.Effects?.EntryWork;
        if (work is not null) work.ControlCounts++;
        for (var i = 0; i < cards.Count && found < cap; i++)
        {
            if (work is not null) work.ControlCountReads++;
            if (cards[i] is Card card && Matches(matching, scope, card))
            {
                first ??= card;
                found++;
            }
        }

        return found;
    }

    private static bool ALibraryHasAtMost(in LiveScope scope, int most)
    {
        foreach (var player in scope.Players)
            if (player.IsInGame && player.Zones.Library.Count <= most) return true;
        return false;
    }

    private static bool AnyOnTheBattlefield(ObjectFilter matching, in LiveScope scope)
    {
        if (scope.You?.Game?.Players is { } seated)
        {
            for (var i = 0; i < seated.Count; i++)
                if (AnyIn(seated[i], matching, scope)) return true;
            return false;
        }

        foreach (var player in scope.Players)
            if (AnyIn(player, matching, scope)) return true;
        return false;
    }

    // Only settled type facts are shared across sources and proposed pairs (CR 508.5, 613.11).
    private static bool IsBattlefieldTypeFilter(ObjectFilter matching) => matching switch
    {
        ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype
            or ObjectFilter.IsHistoricObject => true,
        ObjectFilter.And and => IsBattlefieldTypeFilter(and.A) && IsBattlefieldTypeFilter(and.B),
        ObjectFilter.Or or => IsBattlefieldTypeFilter(or.A) && IsBattlefieldTypeFilter(or.B),
        ObjectFilter.Not not => IsBattlefieldTypeFilter(not.A),
        _ => false,
    };

    internal static bool BattlefieldMeets(ObjectFilter.DeclarationBattlefieldCount filter, in LiveScope scope)
    {
        var remaining = filter.Minimum;
        if (remaining <= 0 || scope.Entering is { } entering && Matches(filter.Matching, scope, entering) && --remaining == 0)
            return true;
        foreach (var player in scope.Players)
        {
            var cards = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < cards.Count; i++)
                if (cards[i] is Permanent { IsPresentOnBattlefield: true } permanent
                    && !ReferenceEquals(permanent, scope.Entering) && !ReferenceEquals(permanent, scope.ProposedSpell)
                    && Matches(filter.Matching, scope, permanent) && --remaining == 0)
                    return true;
        }
        return false;
    }

    private static bool AnyIn(Player player, ObjectFilter matching, in LiveScope scope)
    {
        var cards = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < cards.Count; i++)
            if (cards[i] is Card card && Matches(matching, scope, card)) return true;
        return false;
    }

    // CR 608.2h: a host that has left as well keeps the creature types it last had.
    private static bool SharesCreatureTypeWithHost(in LiveScope scope, Card obj) =>
        scope.HostOfSource is { } host ? CreatureTypes.Share(host, obj)
        : scope.AttachmentState?.DepartedHost?.DamageCharacteristics is { } last
            && last.Subtypes.Any(type => CreatureTypes.IsCreatureType(type) && CurrentCharacteristics.HasSubtype(obj, type));

    private static bool Within(int count, int min, int max) => count >= min && count <= max;

    private static int LifeOf(Player? you)
    {
        return you?.LifeTotal ?? 0;
    }

    private static NotSupportedException Refused(object kind) =>
        new($"The legacy service does not read {kind.GetType().Name} from the game.");
}
