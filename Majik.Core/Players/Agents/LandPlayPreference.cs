using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

public static class LandPlayPreference
{
    /// <summary>The shared land candidate, including a modal land played from a standing permission (CR 305, 712.9).</summary>
    public static ICard? CardIn(PriorityAction action) => action switch
    {
        PriorityAction.PlayLand land => land.Land,
        PriorityAction.CastSpell
        {
            MdfcBackFace: true,
            Card: Card { Zone: ZoneType.Library or ZoneType.Graveyard, MdfcState.CastableBackFace.IsLand: true }
        } face => face.Card,
        _ => null,
    };

    /// <summary>Whether the bot plays <paramref name="land"/> now: one that stays in play, and none that waits for another
    /// land of the hand.</summary>
    internal static bool PlaysNow(ICard land, GameContext game) => Survives(land, game) && !Waits(land, game);

    // One land a turn (CR 305.2). With lands enough, or an attack on the board that kills, the drop goes to a land that takes
    // an attacker out of combat. While the seat is short of lands, it goes to one that makes mana.
    private static bool Waits(ICard land, GameContext game)
    {
        if (land.Zone != ZoneType.Hand) return false;
        var player = game.Self;
        var shortOfLands = ObjectCostActivationPolicy.IsShortOfLands(player);
        if ((!shortOfLands || SacrificeSituation.FacesALethalAttack(player, game.AllPlayers)) && InHand(StopsAnAttacker))
            return !StopsAnAttacker(land);
        return shortOfLands && !CanDevelopMana(land, player) && InHand(other => CanDevelopMana(other, player));

        bool InHand(Func<ICard, bool> wanted)
        {
            var hand = player.Zones.Hand.CardsView;
            for (var i = 0; i < hand.Count; i++)
                if (CurrentCharacteristics.HasType(hand[i], CardType.Land) && wanted(hand[i])
                    && Survives(hand[i], game) && SparesCreatures(hand[i], player)) return true;
            return false;
        }
    }

    /// <summary>False for a land the bot would lose at once: its entry price can't be paid (CR 118.12a), or it is given up
    /// this turn for less than it brings.</summary>
    private static bool Survives(ICard land, GameContext game)
    {
        var player = game.Self;
        var abilities = land.Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbility
                {
                    Definition:
                    {
                        When: TriggerDef.EntersSelf, If: null,
                        Effect: EffectDef.MayPay { Who: null, Otherwise: EffectDef.SacrificeSource, Price: var price },
                    },
                }) continue;
            if (price is CostDef.Mana mana
                && new ManaAvailability(PaymentContext.For(player)).CanPayWithAnySource(
                    ManaCost.Parse(mana.Cost), ManaSpendContext.None) == ManaAffordability.Impossible)
                return false;
            if (price is CostDef.ReturnPermanents returned && land is Permanent permanent
                && !ReturnPricePolicy.SurvivesEntry(permanent, player, returned))
                return false;
        }
        var expiring = false;
        for (var i = 0; i < abilities.Count && !expiring; i++)
            expiring = land is Permanent entrant && abilities[i] is TriggeredAbility
            {
                Definition: { Optional: false, When: TriggerDef.EachPlayerStep { Step: StepStateType.End }, Effect: EffectDef.SacrificeSource, If: { } condition },
            } && condition.Holds(entrant, player);

        // A land that demands sacrifice on the next land play already has its mana offer in the current board.
        Permanent? replaced = null;
        var battlefield = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < battlefield.Count && replaced is null; i++)
            if (battlefield[i] is Permanent permanent && LeavesForTheNextLand(permanent)) replaced = permanent;
        if (!expiring && replaced is null) return true;
        return FundsSpellThisTurn(game, land, replaced)
            || !expiring && replaced is not null && DevelopsMoreMana(player, land, replaced);
    }

    // CR 305.1, 605.3. Spend a land's mana first if the entry price can take it tapped.
    // A price that must take an untapped land has to come first instead.
    internal static bool NeedsManaBeforeReturn(ICard card, ICard land, Player player)
    {
        var abilities = land.Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbility { Definition: { When: TriggerDef.EntersSelf,
                Effect: EffectDef.MayPay { Otherwise: EffectDef.SacrificeSource,
                    Price: CostDef.ReturnPermanents { Untapped: false } price } } }
                || land is not Permanent entrant || card is not Card spell || spell.ManaCostValue.CheapestTotal == 0
                || CurrentCharacteristics.HasType(card, CardType.Land)) continue;
            var cost = ReturnPricePolicy.Bind(price, entrant, player);
            if (cost.EligibleCards(player).FirstOrDefault() is not Permanent { IsTapped: false } leaving) return false;
            var available = new ManaAvailability(PaymentContext.For(player));
            var spend = ManaSpendContext.ForProspectiveCast(spell, player);
            return available.CanPayWithAnySource(spell.ManaCostValue, spend, excludedSource: leaving) == ManaAffordability.Impossible
                && available.CanPayWithAnySource(spell.ManaCostValue, spend) == ManaAffordability.Payable;
        }
        return false;
    }

    private static bool LeavesForTheNextLand(Permanent permanent)
    {
        var abilities = permanent.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility
                { Definition: { Optional: false, When: TriggerDef.LandPlayed { Who: TriggerPlayer.You, Another: true }, If: null, Effect: EffectDef.SacrificeSource } }) return true;
        return false;
    }

    // Compare the mana after untap and after the remaining land drops. A two-mana land can buy a turn,
    // but keeping it forever prevents a hand with several more land drops from developing (CR 305.2).
    private static bool DevelopsMoreMana(Player player, ICard land, Permanent replaced)
    {
        var current = player.Zones.Battlefield.CardsView.Sum(SustainedMana);
        var future = current - SustainedMana(replaced) + SustainedMana(land);
        foreach (var other in player.Zones.Hand.CardsView)
            if (!ReferenceEquals(land, other) && CurrentCharacteristics.HasType(other, CardType.Land))
                future += SustainedMana(other);

        return future > current && player.Zones.Hand.CardsView.Any(card =>
            card is Card spell && !CurrentCharacteristics.HasType(spell, CardType.Land)
            && spell.ManaCostValue.CheapestTotal > current);
    }

    private static int SustainedMana(ICard card) => card.Abilities.OfType<IManaAbility>()
        .Where(ability => ability.TapsAsCost && !ability.HasAdditionalCost && ability.SpendRestriction is null)
        .Select(ability => ability.ManaGenerated.TotalValue).DefaultIfEmpty().Max();

    private static bool FundsSpellThisTurn(GameContext game, ICard land, Permanent? replaced)
    {
        var player = game.Self;
        if (!game.IsOwnMainPhase(player) || game.Stack.Count != 0) return false;
        var mana = new ManaAvailability(PaymentContext.For(player));
        foreach (var output in land.Abilities.OfType<IManaAbility>().Where(ability =>
            ability.TapsAsCost && !ability.HasAdditionalCost && ability.SpendRestriction is null))
        {
            var projected = ManaCounts.Of(output.ManaGenerated);
            if (projected.IsEmpty) continue;
            foreach (var spell in player.Zones.Hand.CardsView.OfType<Card>())
            {
                if (ReferenceEquals(land, spell) || CurrentCharacteristics.HasType(spell, CardType.Land)
                    || spell.ManaCostValue.HasX) continue;
                var spend = ManaSpendContext.ForProspectiveCast(spell, player);
                if (mana.CanPayWithAnySource(spell.ManaCostValue, spend) == ManaAffordability.Impossible
                    && mana.CanPayWithAnySource(spell.ManaCostValue, spend, excludedSource: replaced,
                        projectedMana: projected) == ManaAffordability.Payable) return true;
            }
        }
        return false;
    }

    /// <summary>False for a land in hand that keeps a creature alive there: one whose size counts the hand would die as the
    /// land is played (CR 704.5f-g).</summary>
    internal static bool SparesCreatures(ICard land, Player player) => !EntrySizePolicy.EndsACreature(land, player);

    /// <summary>Use expiring permissions first, then clear the known library top or keep a land in hand for later.</summary>
    public static (int Deadline, int Zone) Order(ICard land) => (ExilePlayPermission.PlayPriority(land), land.Zone switch
    {
        ZoneType.Library => 0,
        ZoneType.Graveyard => 1,
        ZoneType.Hand => 2,
        _ => 3,
    });

    // Its own mana ability, a land it finds, a basic land type it gives (CR 305.6) or the land in play it enters as.
    private static bool CanDevelopMana(ICard land, Player player)
    {
        var abilities = land.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is IManaAbility
                or ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.SearchForLands
                    { To: FoundLandsGo.OntoTheBattlefield or FoundLandsGo.OntoTheBattlefieldTapped } } }
                or TriggeredAbility { Definition: { Effect: EffectDef.SearchForLands
                    { To: FoundLandsGo.OntoTheBattlefield or FoundLandsGo.OntoTheBattlefieldTapped } } })
                return true;
        if (land is not Card { Definition.Faces: [var face, ..] }) return false;
        foreach (var ability in face.Abilities)
            if (ability is AbilityDef.Static { Effect: { } standing } && standing.Parts.Any(static part =>
                    part is LayerPart.Type { Change: TypeChange.AddTypes { Subtypes: var added } }
                    && added.Any(BasicLandManaColors.Map.ContainsKey))
                || ability is EntersAsCopyDef && player.Game?.Players.Any(static seat => seat.Zones.Battlefield.CardsView.Any(
                    static other => CurrentCharacteristics.HasType(other, CardType.Land)
                        && other.Abilities.Any(static own => own is IManaAbility))) == true)
                return true;
        return false;
    }

    private static bool StopsAnAttacker(ICard land)
    {
        var abilities = land.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: { } effect, Targets.Count: > 0 } }
                && effect.IncludesTurnDamagePrevention()) return true;
        return false;
    }
}
