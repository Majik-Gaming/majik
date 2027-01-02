using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bot's one rule for the life its own spells and abilities take from it (CR 119.3, 704.5a), beside
/// the client bot's DrawRule and read from the same effect definitions (<see cref="EffectDef.LifeChange"/>): what it chooses
/// may not take its last life, counting what a cost pays, what it gives back and what already waits on the stack. A
/// draw of the game is taken only when the bot is lost without it (CR 104.4a). Life totals and the stack are public; a
/// card no definition reads is not judged.
/// </summary>
public static partial class LifeLossRule
{
    /// <summary>Whether the bot holds this activation, or this cast that pays life as well; a cast's own effect is asked
    /// of <see cref="RefusesCast"/> with the spell already read.</summary>
    /// <param name="chooseX">The X the bot would announce for a spell; null: it sizes none, so 1, the least worth casting
    /// for.</param>
    public static bool Refuses(GameContext ctx, Player self, PriorityAction action,
        Func<GameContext, Player, ICard, int>? chooseX = null)
    {
        switch (action)
        {
            case PriorityAction.CastSpell cast when cast.MdfcBackFace != true:
                if (BotLifePolicy.LifePaidBy(cast) is var paid && paid == 0) return false;
                return RefusesCast(ctx, self, cast.Card,
                    ctx.SpellDefinitions?.Invoke(cast.Card, self)?.AsAnnounced(cast.AdditionalCosts, cast.AlternativeCost),
                    free: cast.AlternativeCost is not null, chooseX: chooseX,
                    paid: paid + BotLifePolicy.PhyrexianLifeNeeded(cast, self, ctx.AllPlayers, ctx.ActivePlayer),
                    alternative: cast.AlternativeCost, additional: cast.AdditionalCosts);
            case PriorityAction.ActivateAbility { Ability: var ability }:
                return RefusesActivation(ctx, self, ability, action);
            case PriorityAction.ActivateLoyaltyAbility { Ability: var loyalty }:
                return RefusesActivation(ctx, self, loyalty, action);
            default:
                return false;
        }
    }

    /// <summary>Whether the bot holds a cast of <paramref name="card"/> as <paramref name="definition"/> announces it.
    /// <paramref name="free"/>: no mana cost is paid, so an announced X is <paramref name="freeX"/>. An
    /// <paramref name="alternative"/> or <paramref name="additional"/> cost can still take mana, which a spell may count.</summary>
    public static bool RefusesCast(GameContext ctx, Player self, ICard card, SpellDefinition? definition, bool free,
        int paid = 0, int? freeX = null, Func<GameContext, Player, ICard, int>? chooseX = null,
        IAlternativeCost? alternative = null, IReadOnlyList<IAdditionalCost>? additional = null)
    {
        if (LethalUpkeepLoss(ctx, self, card)) return true;
        definition = CastManaDrawForecast.BeforePayment(definition, ctx, self, card, free, alternative, additional);
        if (!TakesLife(card, definition)) return false;
        if ((CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery))
            && OnlyGainsInVain(definition?.Effect, self)) return true;
        var x = !(definition?.HasVariableX ?? false) ? 0
            : free || !ManaCost.Parse(card.ManaCost ?? "").HasX ? freeX ?? 0 : chooseX?.Invoke(ctx, self, card) ?? 1;
        var effects = EffectsOf(card, definition);
        return !Spares(ctx, self, card, effects, x, paid)
            && Judge(ctx, self, card, effects, RequestsOf(card, definition), x, paid);
    }

    // CR 503.1a, 603.3a, 704.5a: hold a permanent whose mandatory upkeep instruction would finish its controller on the
    // next circuit of the table while an opponent can survive it.
    private static bool LethalUpkeepLoss(GameContext game, Player caster, ICard card)
    {
        if (!IsLow(caster) || card is not Permanent { Definition.Faces: [var face] }) return false;
        var own = OwnUpkeepLoss(caster, face.Abilities);
        if (own > 0)
        {
            // What it already controls takes its part in the same upkeep.
            foreach (var other in caster.Zones.Battlefield.CardsView)
                if (other is Permanent { Definition.Faces: [var standing] } permanent && permanent.IsPresentOnBattlefield)
                    own += OwnUpkeepLoss(caster, standing.Abilities);
            if (LifePayment.IsLethal(caster, own)) return true;
        }
        return LethalEachUpkeepLoss(game, caster, card, face.Abilities);
    }

    private static int OwnUpkeepLoss(Player player, Seq<Layers.AbilityDef> abilities)
    {
        var lost = 0;
        for (var index = 0; index < abilities.Count; index++)
            if (abilities[index] is TriggeredAbilityDef
                {
                    When: TriggerDef.YourStep { Step: StateMachine.StepStateType.Upkeep }, Optional: false, If: null,
                    Effect: var effect,
                }) lost += effect.OwnUpkeepLoss(player);
        return lost;
    }

    private static bool LethalEachUpkeepLoss(GameContext game, Player caster, ICard card, Seq<Layers.AbilityDef> abilities)
    {
        List<EffectDef>? taking = null;
        for (var index = 0; index < abilities.Count; index++)
            if (abilities[index] is TriggeredAbilityDef
                {
                    When: TriggerDef.EachUpkeep, Optional: false, If: null, Targets.Count: 0, Effect: var effect,
                } && effect.TakesLife()) (taking ??= []).Add(effect);

        if (taking is null || LostInACircuit(caster) < caster.LifeTotal) return false;
        foreach (var opponent in game.Opponents)
            if (opponent.IsInGame && LostInACircuit(opponent) < opponent.LifeTotal) return true;
        return false;

        // "That player" is each player once, in their own upkeep.
        int LostInACircuit(Player player)
        {
            var lost = 0;
            foreach (var active in game.AllPlayers)
            {
                if (!active.IsInGame) continue;
                var probe = new LibraryTakeProbe(caster, card, 0, game, []) { TriggeringPlayer = active };
                foreach (var effect in taking) lost -= effect.LifeChange(probe, player);
            }
            return lost;
        }
    }

    /// <summary>From 8 life down the bot spends mana on a small gain, and doesn't give its own life for the same loss of each
    /// opponent.</summary>
    internal static bool IsLow(Player self) => self.LifeTotal <= 8;

    /// <summary>Whether all <paramref name="effect"/> does is give <paramref name="self"/> life that would now be no gain or a
    /// loss (CR 119.7, 614.6). No standing rule reads the amount to tell which, so 1 answers for an amount not known yet.</summary>
    internal static bool OnlyGainsInVain(EffectDef? effect, Player self, EffectContext? resolving = null) =>
        effect?.OnlyGainsInVain(self, resolving) == true;

    /// <summary>The largest X from <paramref name="largest"/> down that the bot can cast <paramref name="card"/> for and
    /// live; <paramref name="largest"/> for a spell that takes no life.</summary>
    public static int CapX(GameContext ctx, Player self, ICard card, SpellDefinition? definition, int largest)
    {
        if (!TakesLife(card, definition)) return largest;
        var effects = EffectsOf(card, definition);
        var x = largest;
        while (x > 0 && !Spares(ctx, self, card, effects, x, paid: 0)
            && Judge(ctx, self, card, effects, RequestsOf(card, definition), x, paid: 0)) x--;
        return x;
    }

    /// <summary>The same for an announced X of an activated ability.</summary>
    public static int CapX(GameContext ctx, Player self, ActivatedAbility ability, int largest)
    {
        if (ability is not { Source: ICard source, Definition: ActivatedAbilityDef { Effect: var effect } }
            || !effect.TakesLife()) return largest;
        var x = largest;
        while (x > 0 && !Spares(ctx, self, source, [effect], x, paid: 0)
            && Judge(ctx, self, source, [effect], ability.TargetRequests, x, paid: 0)) x--;
        return x;
    }

    private static bool RefusesActivation(GameContext ctx, Player self, IAbility ability, PriorityAction action)
    {
        var (source, effect, requests) = ability switch
        {
            ActivatedAbility { Source: ICard s, Definition: ActivatedAbilityDef def } a => (s, def.Effect, a.TargetRequests),
            LoyaltyAbility { DefinedEffect: { } defined } l => (l.Source, defined, l.TargetRequests),
            _ => default,
        };
        if (effect is null || !effect.TakesLife()) return false;
        if (ability is ActivatedAbility && OnlyGainsInVain(effect, self)) return true;
        // An announced X is sized by its own prompt (CapX); 1 is the least worth activating for.
        return Judge(ctx, self, source!, [effect], requests!, x: 1, BotLifePolicy.LifePaidBy(action));
    }

    private static readonly IReadOnlyList<Player>[] NoPlayer = [[]];

    // The bot lives even with every player named, so no target pool is read.
    private static bool Spares(GameContext ctx, Player self, ICard source, IReadOnlyList<EffectDef> effects, int x, int paid) =>
        paid - Change(ctx, self, source, effects, ctx.AllPlayers, x, self) < self.LifeTotal - Waiting(ctx, self, source);

    // A spell's own instruction, or what a permanent must do as it enters.
    private static bool TakesLife(ICard card, SpellDefinition? definition)
    {
        if (CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery))
            return definition?.Effect?.TakesLife() == true;
        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility { MandatoryEntryEffect: { } entry } && entry.TakesLife()) return true;
        return false;
    }

    private static IReadOnlyList<EffectDef> EffectsOf(ICard card, SpellDefinition? definition) =>
        CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery)
            ? definition?.Effect is { } effect ? [effect] : []
            : [.. card.Abilities.OfType<TriggeredAbility>().Select(t => t.MandatoryEntryEffect).OfType<EffectDef>()];

    private static IReadOnlyList<TargetRequest> RequestsOf(ICard card, SpellDefinition? definition) =>
        CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery)
            ? definition?.TargetRequests ?? []
            : [.. card.Abilities.OfType<TriggeredAbility>().Where(t => t.MandatoryEntryEffect is not null)
                .SelectMany(t => t.TargetRequests)];

    /// <summary>The player targets it could name: each on its own, and nobody when it need name none ("any target" with a
    /// creature to take, "up to one target player").</summary>
    public static IEnumerable<IReadOnlyList<Player>> PlayerChoices(GameContext ctx, Player self, ICard source,
        IReadOnlyList<TargetRequest> requests)
    {
        var chooser = new TargetChooser(self, source, SourceIsSpell: true);
        List<IReadOnlyList<Player>> choices = [];
        var mustName = false;
        foreach (var request in requests)
        {
            var (named, other) = (false, request.MinTargets == 0);
            foreach (var candidate in TargetEvaluator.Candidates(request.Spec, ctx, chooser))
            {
                if (candidate is not Player player) { other = true; continue; }
                named = true;
                if (!choices.Exists(choice => choice.Contains(player))) choices.Add([player]);
            }
            mustName |= named && !other;
        }
        if (!mustName) choices.Add([]);
        return choices;
    }

    // True when every way of aiming it takes the bot's last life and does not end the game no worse than it was.
    private static bool Judge(GameContext ctx, Player self, ICard source, IReadOnlyList<EffectDef> effects,
        IReadOnlyList<TargetRequest> requests, int x, int paid)
    {
        var left = self.LifeTotal - Waiting(ctx, self, source);
        // Most name no player: no pool is read for them.
        foreach (var targeted in requests.Count == 0 ? NoPlayer : PlayerChoices(ctx, self, source, requests))
        {
            var lost = paid - Change(ctx, self, source, effects, targeted, x, self);
            if (lost <= 0 || lost < left) return false;
            if (left <= 0 && ctx.AllPlayers.All(o => ReferenceEquals(o, self) || o.HasLost
                    || o.LifeTotal + Change(ctx, self, source, effects, targeted, x, o) <= 0))
                return false;
        }
        return true;
    }

    private static int Change(GameContext ctx, Player controller, ICard source, IReadOnlyList<EffectDef> effects,
        IReadOnlyList<Player> targeted, int x, Player player, int? triggeringCastManaSpent = null)
    {
        var probe = new LibraryTakeProbe(controller, source, x, ctx, targeted)
            { TriggeringCastManaSpent = triggeringCastManaSpent };
        if (effects.Count == 1) return effects[0].LifeChange(probe, player);
        // Triggers of their own, with state-based actions between them (CR 704.3): what one gives may come too late.
        var change = 0;
        foreach (var effect in effects) change += Math.Min(0, effect.LifeChange(probe, player));
        return change;
    }

    // What the spells and abilities on the stack will take; what they give comes after what is chosen now.
    private static int Waiting(GameContext ctx, Player self, ICard? asking)
    {
        var lost = 0;
        if (ctx.Stack.IsEmpty) return lost;
        foreach (var waiting in ctx.Stack.GetAll())
        {
            (Player controller, ICard? source, IReadOnlyList<EffectDef> effects, IEnumerable<Player> targeted, int x) = waiting switch
            {
                Majik.Core.Spells.Spell spell when !ReferenceEquals(spell.Card, asking) => (spell.Controller, spell.Card,
                    WaitingEffects(ctx, spell),
                    spell.ChosenTargets.OfType<Player>(), spell.ChosenX ?? 0),
                TriggeredAbility { Source: ICard s, DefinedEffect: { } effect } trigger => (trigger.Controller, s, [effect],
                    trigger.ChosenTargets.SelectMany(t => t).OfType<Player>(), 0),
                ActivatedAbility { Source: ICard s } activated
                    when activated.AsPrinted().Definition is ActivatedAbilityDef def => (activated.Controller, s, [def.Effect],
                    activated.ChosenTargets.SelectMany(t => t).OfType<Player>(), activated.AnnouncedX ?? 0),
                _ => (self, null, [], [], 0),
            };
            if (source is not null && effects.Any(effect => effect.TakesLife()))
                lost += Math.Max(0, -Change(ctx, controller, source, effects, [.. targeted], x, self,
                    (waiting as TriggeredAbility)?.TriggeringCastManaSpent));
        }
        return lost;
    }

    private static IReadOnlyList<EffectDef> WaitingEffects(GameContext ctx, Majik.Core.Spells.Spell spell)
    {
        var definition = ctx.SpellDefinitions?.Invoke(spell.Card, spell.Controller);
        return EffectsOf(spell.Card, CastManaDrawForecast.OnStack(definition, spell));
    }

    /// <summary>Whether the bot says no to an offer that takes its last life ("... and lose 2 life?").</summary>
    public static bool DeclinesOffer(GameContext? ctx, Player self, string question)
    {
        var taken = 0;
        foreach (Match match in Offered().Matches(question))
            if (!match.Groups["other"].Success) taken += int.Parse(match.Groups["count"].Value);
        return taken > 0 && taken >= self.LifeTotal - (ctx is null ? 0 : Waiting(ctx, self, asking: null));
    }

    [GeneratedRegex(@"(?<other>\b(?:opponents?|player)(?: may)? )?\b(?:loses?|pay) (?<count>\d+) life\b|\b(?<count>\d+) damage to you\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Offered();
}
