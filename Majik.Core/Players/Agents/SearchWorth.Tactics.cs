using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

internal static partial class SearchWorth
{
    private static bool KillsNow(GameContext game, ICard card)
    {
        var self = game.Self;
        if (CastWayDef.RequiredOf(card) is not null
            || game.SpellDefinitions?.Invoke(card, self) is not { } printed) return false;
        var chooser = new TargetChooser(self, card, SourceIsSpell: true);
        EffectContext? context = null;
        for (var slot = 0; slot < printed.TargetRequests.Count; slot++)
        {
            var request = printed.TargetRequests[slot];
            var effect = TargetEffect.OfSpell(card, request, slot, printed.TargetRequests.Count);
            if (effect.Damage <= 0) continue;
            foreach (var candidate in TargetEvaluator.Candidates(request.Spec, game, chooser))
            {
                if (candidate is not Player { HasLost: false } opponent || !ContextOpponents.AreOpposed(self, opponent))
                    continue;
                context ??= new EffectContext(ResolutionContext.For(self, null, game, null), card);
                if (SacrificeGain.PlayerDamageWorth(effect.Damage, context, opponent) >= SacrificeGain.Win - 1)
                    return true;
            }
        }
        return printed.Effect is EffectDef.DealDamage { Amount: QuantityDef.Fixed group, Players: DamagedPlayers.Opponents }
            && OpponentDamageWorth.For(game, card, group.Value) >= SacrificeGain.Win;
    }

    private static bool StopsLethalAttack(GameContext game, ICard card, bool canCastSorcery)
    {
        var self = game.Self;
        if (!canCastSorcery && !TimingRules.CanCastAtInstantSpeed(card, self)) return false;
        if (card is Permanent blocker && CurrentCharacteristics.HasType(blocker, CardType.Creature)
            && !SacrificeSituation.FacesALethalAttack(self, game.AllPlayers, withoutAttacker: null, blocker))
            return true;

        if (game.SpellDefinitions?.Invoke(card, self) is not { } printed) return false;
        for (var slot = 0; slot < printed.TargetRequests.Count; slot++)
        {
            var request = printed.TargetRequests[slot];
            var effect = TargetEffect.OfSpell(card, request, slot, printed.TargetRequests.Count);
            if (effect.Polarity != TargetPolarity.Harmful) continue;
            foreach (var candidate in TargetEvaluator.Candidates(request.Spec, game,
                new TargetChooser(self, card, SourceIsSpell: true)))
            {
                if (candidate is not Permanent { Controller: { } opponent } attacker
                    || !ContextOpponents.AreOpposed(self, opponent) || !attacker.IsEffectivelyCreature()) continue;
                var damage = StandingDamageForecast.Arriving(self.Replacements, attacker, effect.Damage, card);
                var stops = damage > 0 && TargetedDamageActivationPolicy.Fells(attacker, damage, card is Permanent dealer && CombatAbilities.HasDeathtouch(dealer))
                    || effect.Shrink > 0 && SacrificeGain.ShrinksToDeath(attacker, effect.Shrink)
                    || effect.Destroys && !CombatAbilities.HasIndestructible(attacker)
                        && !attacker.HasRegenerationShield && !ShieldCounterValue.HasShield(attacker)
                    || effect.Holds && effect.LeavesTapped == true
                    || Removes(printed.Effect, slot);
                if (stops && !SacrificeSituation.FacesALethalAttack(self, game.AllPlayers, attacker, extraBlocker: null))
                    return true;
            }
        }
        return false;
    }

    private static bool Removes(EffectDef? effect, int slot) => effect switch
    {
        EffectDef.Exile { Who: Affected.Target exile } => exile.Slot == slot,
        EffectDef.ReturnToOwnersHand { Who: Affected.Target bounce } => bounce.Slot == slot,
        EffectDef.ShufflePermanentAndReveal shuffle => shuffle.Who.Slot == slot,
        EffectDef.Sequence sequence => sequence.Steps.Any(step => Removes(step, slot)),
        _ => false,
    };

    private readonly record struct GraveyardUse(ObjectFilter Filter, EffectDef.ReturnFromGraveyard Effect, int Count);

    private static ICard? PickForGraveyard(GameContext game, IReadOnlyList<ICard> offered, LibrarySearchPick pick)
    {
        var self = game.Self;
        var uses = GraveyardUses(self, game);
        var available = self.Zones.Graveyard.CardsView.Concat(pick.Found);
        var best = offered.MaxBy(card => (Benefit(card), -SacrificeTradePolicy.CardValue(card)))!;
        return pick.MayStop && Benefit(best) == 0 ? null : best;

        int Benefit(ICard card)
        {
            var value = GraveyardHateActivationPolicy.HasGraveyardAbility(card)
                ? CreatureSacrificeActivationPolicy.PointsPerCard + SacrificeTradePolicy.CardValue(card) : 0;
            foreach (var use in uses)
                if (Matches(use.Filter, card, self) && available.Count(other =>
                    Matches(use.Filter, other, self) && GraveyardReturnPolicy.TargetValue(use.Effect, other, self) > 0) < use.Count)
                    value = Math.Max(value, GraveyardReturnPolicy.TargetValue(use.Effect, card, self));
            return value;
        }
    }

    private static int GraveyardGain(Player player, EffectDef.SearchForLands search, GameContext? game, int amount)
    {
        var uses = GraveyardUses(player, game);
        var possible = SeatLibrary.PossibleLibraryNames(player, out var unidentified);
        var prints = possible.Distinct(StringComparer.OrdinalIgnoreCase).Select(PossiblePrint).ToArray();
        var needed = 0;
        foreach (var use in uses)
        {
            if (Disjoint(search.Finds, use.Filter)) continue;
            if (!unidentified && !prints.Any(print => print is null
                    || KnownMatch(search.Finds, print) != false && KnownMatch(use.Filter, print) != false)) continue;
            var ready = player.Zones.Graveyard.CardsView.Count(card =>
                Matches(use.Filter, card, player) && GraveyardReturnPolicy.TargetValue(use.Effect, card, player) > 0);
            needed = (int)Math.Min(amount, (long)needed + Math.Max(0, use.Count - ready));
        }
        // Deck-list names may identify a card with flashback, unearth, or another printed use from the graveyard.
        // No property of an unseen object is consulted here (CR 401.2).
        foreach (var name in possible)
        {
            if (NamedCardFactory.DeclaredDefinitionOf(name) is not { Faces: [var face, ..] }) continue;
            if (KnownMatch(search.Finds, face.Printed) != false && face.Abilities.Any(IsGraveyardAbility))
                needed = Math.Min(amount, needed + 1);
        }
        return needed * CreatureSacrificeActivationPolicy.PointsPerCard;
    }

    private static bool IsGraveyardAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef { ActivatedFrom: ZoneType.Graveyard }
            or TriggeredAbilityDef { FunctionsIn: ZoneType.Graveyard }
            or CastWayDef { From: ZoneType.Graveyard }
            or FlashbackDef or EscapeDef or HarmonizeDef or GraveyardKeywordCastDef or GraveyardCastPermissionDef
        || ability is ZoneKeywordDef keyword && ZoneKeywords.Family(keyword.Marker.Name)?.Zone == ZoneType.Graveyard;

    private static List<GraveyardUse> GraveyardUses(Player self, GameContext? game)
    {
        var uses = new List<GraveyardUse>();
        foreach (var card in self.Zones.Hand.CardsView)
            AddSpell(card);
        foreach (var card in self.Zones.Graveyard.CardsView)
        {
            if (GraveyardHateActivationPolicy.HasGraveyardAbility(card)) AddSpell(card);
            AddActivations(card);
        }
        foreach (var card in self.Zones.Battlefield.CardsView)
            AddActivations(card);
        return uses.GroupBy(use => (use.Filter, use.Effect)).Select(group => new GraveyardUse(
            group.Key.Filter, group.Key.Effect, (int)Math.Min(int.MaxValue, group.Sum(use => (long)use.Count)))).ToList();

        void AddSpell(ICard card)
        {
            if (card is not Card concrete) return;
            if (concrete.Definition is { } definition
                && (definition.AnnouncedFace(concrete) ?? definition.Faces[0]).Spell is { } spell)
                Add(spell.Effect, spell.Targets);
            else if (game?.SpellDefinitions?.Invoke(card, self) is { Effect: { } effect } legacy)
                Add(effect, legacy.TargetRequests.Select(ask => ask.Spec).ToArray());
        }

        void AddActivations(ICard card)
        {
            foreach (var ability in card.Abilities)
                if (ability is ActivatedAbility { Definition: ActivatedAbilityDef frame } activated && ActivationZone.Of(activated) == card.Zone)
                    Add(frame.Effect, frame.Targets);
        }

        void Add(EffectDef effect, IReadOnlyList<TargetSpec> targets)
        {
            switch (effect)
            {
                case EffectDef.Sequence joined:
                    foreach (var step in joined.Steps) Add(step, targets);
                    break;
                case EffectDef.ReturnFromGraveyard { Who: Affected.Target { Slot: var slot } } back:
                    AddTarget(back, slot, targets);
                    break;
                case EffectDef.ReturnFromGraveyard { Who: Affected.YourGraveyardCards all } back:
                    uses.Add(new(all.Filter, back, int.MaxValue));
                    break;
                case EffectDef.ReturnFromGraveyard { Who: Affected.AllGraveyardCards all } back:
                    uses.Add(new(all.Filter, back, int.MaxValue));
                    break;
                case EffectDef.ReanimateAndAttach aura:
                    AddTarget(new(new Affected.Target(aura.TargetSlot ?? 0), new ReturnTo.Battlefield()),
                        aura.TargetSlot ?? 0, targets);
                    break;
            }
        }

        void AddTarget(EffectDef.ReturnFromGraveyard back, int slot, IReadOnlyList<TargetSpec> targets)
        {
            if ((uint)slot < (uint)targets.Count && targets[slot].Filter is ZoneSelector { IsGraveyard: true } zone
                && zone.Graveyard != GraveyardTargetScope.Opponent)
                uses.Add(new(zone.Filter, back, targets[slot].Max));
        }
    }

    private static bool Matches(ObjectFilter filter, ICard card, Player self) =>
        card is Card concrete && LiveDefinition.Matches(filter, new LiveScope(null, self, null), concrete);

    private static bool Disjoint(ObjectFilter a, ObjectFilter b) => (a, b) switch
    {
        (ObjectFilter.And both, _) => Disjoint(both.A, b) || Disjoint(both.B, b),
        (_, ObjectFilter.And both) => Disjoint(a, both.A) || Disjoint(a, both.B),
        (ObjectFilter.HasCardType type, ObjectFilter.Not(ObjectFilter.HasCardType other)) => type == other,
        (ObjectFilter.Not(ObjectFilter.HasCardType type), ObjectFilter.HasCardType other) => type == other,
        _ => false,
    };

    private static PrintedFace? PossiblePrint(string name) =>
        EmbeddedCardRepository.Shared.GetByName(name) is { Faces.Count: <= 1 } row
            ? SeedFaces.Printed(row.Faces.FirstOrDefault() ?? SeedFaces.RowFace(row)) : null;

    private static bool? KnownMatch(ObjectFilter filter, PrintedFace face) => filter switch
    {
        ObjectFilter.HasName named => string.Equals(named.Name, face.Name, StringComparison.OrdinalIgnoreCase),
        ObjectFilter.HasCardType type => face.Types.Contains(type.Type),
        ObjectFilter.HasCardSubtype type => face.Subtypes.Contains(type.Subtype),
        ObjectFilter.HasCardSupertype type => face.Supertypes.Contains(type.Supertype),
        ObjectFilter.And both => KnownMatch(both.A, face) & KnownMatch(both.B, face),
        ObjectFilter.Or either => KnownMatch(either.A, face) | KnownMatch(either.B, face),
        ObjectFilter.Not not => !KnownMatch(not.A, face),
        _ => null,
    };
}
