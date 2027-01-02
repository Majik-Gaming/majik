using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Stack;
using Majik.Core.Targeting;

namespace Majik.Bot.Search;

/// <summary>
/// The bot's one rule for cards leaving a library by a draw or a mill it chooses (CR 121.2, 121.4, 704.5b), read from
/// the effect definitions (<see cref="EffectDef.CardsTakenFromLibrary"/>), for casts, activations, offers, targets and
/// X alike. It keeps one card for its next draw step beside committed draws, unless what it does wins
/// now or an empty library can't lose it the game. It takes a draw that finishes an opponent. Library sizes are public
/// (CR 401.3); no card of a library is read.
/// </summary>
internal static partial class DrawRule
{
    private const int NextDrawStep = 1;

    // An X larger than any library, to ask what an action could ever take.
    private const int AnyX = 1000;

    private static int Library(Player player) => player.Zones.Library.CardsView.Count;

    private static bool Saved(Player player) => player.Replacements?.SavesFromEmptyLibrary(player) == true;

    /// <summary>The cards <paramref name="self"/> can still take from its own library; may be negative.</summary>
    /// <remarks><paramref name="asking"/>: the card being cast, whose own draw is judged and is not also a waiting one.
    /// A spell or ability that asks as it resolves is off the stack already.</remarks>
    public static int Spare(GameContext? ctx, Player self, ICard? asking = null) =>
        Saved(self) ? int.MaxValue : Library(self) - Pending(ctx, self, asking) - NextDrawStep;

    /// <summary>What a spell or ability does that could take cards from a library.</summary>
    private sealed record Action(Player Controller, ICard Source, IReadOnlyList<EffectDef> Effects,
        IReadOnlyList<TargetRequest> Requests, int Printed = 0, bool Entering = false, int? TriggeringAmount = null,
        Player? TriggeringPlayer = null, int? TriggeringCastManaSpent = null)
    {
        public int Takes(GameContext? ctx, Player player, IReadOnlyList<Player> targeted, int x, bool drawsOnly = false)
        {
            var probe = new LibraryTakeProbe(Controller, Source, x, ctx, targeted, drawsOnly)
            {
                Entering = Entering, TriggeringAmount = TriggeringAmount, TriggeringPlayer = TriggeringPlayer,
                TriggeringCastManaSpent = TriggeringCastManaSpent,
            };
            var taken = ReferenceEquals(player, Controller) ? Printed : 0;
            foreach (var effect in Effects) taken += effect.CardsTakenFromLibrary(probe, player);
            return taken;
        }
    }

    // ---- The actions the bot chooses ------------------------------------

    /// <summary>Whether the bot holds this cast: it would draw itself out, or it is a draw of no card.</summary>
    public static bool RefusesCast(GameContext ctx, Player self, ICard card, bool free, int? freeX,
        SpellDefinition? definition)
    {
        if (HoldUnsafeSearchAndDraw.SearchDrawSafety(definition?.Effect, ctx, card) is bool safe) return !safe;
        var action = OfCard(self, card, definition);
        var forecast = Library(self) < UpkeepForecastLimit && !Saved(self);
        if (!Saved(self) && MillsItsOwnBoard(ctx, self, card)) return true;
        UpkeepDraw[] added = forecast && CurrentCharacteristics.IsNonlandPermanentCard(card)
            ? NewUpkeepDraws(ctx, self, card)
            : [];
        if (action is null) return HoldsForUpkeep();
        // At a table a draw that waits for a bigger X costs games: the other bots count each card in a hand as a threat
        // (OpponentThreat) and attack whoever holds it. There it is cast as any other spell, even for X = 0.
        var waitsForX = definition is { HasVariableX: true } && OpponentThreat.IsTable(ctx);
        var nothingElse = !waitsForX && definition is not null && PureDraw(definition.Effect)
            && !EmptySpellRule.HasCastTrigger(self) && !card.Abilities.Any(EmptySpellRule.OnACast);
        // Most spells draw nothing: no target or X is read for them.
        if (!nothingElse && !CanTake(ctx, action)) return HoldsForUpkeep();
        var x = !(definition?.HasVariableX ?? false) ? 0
            : free || !XCastRule.HasX(card) ? freeX ?? 0 : XCastRule.ChooseX(ctx, self, card);
        // A joined spell can benefit from its other steps even when the target has nothing to discard (CR 608.2c).
        var joinedDiscard = DiscardWorth.JoinedSpellValue(definition, card, ctx);
        return Refuses(ctx, self, action, x, nothingElse, forecast ? added : null, joinedDiscard > 0);

        bool HoldsForUpkeep() => added.Length > 0
            && CostsTheNextDraw(ctx, self, card, added, Spare(ctx, self, card) + NextDrawStep, taken: 0);
    }

    /// <summary>Whether the bot holds this activation, for the same reasons.</summary>
    public static bool RefusesActivation(GameContext ctx, Player self, IAbility ability)
    {
        var action = OfAbility(self, ability);
        if (action is null || !CanTake(ctx, action)) return false;
        // An announced X is sized by the X prompt (LargestSafeX); one card is the least it can draw.
        var x = action.Effects.Any(e => e.DrawsAnnouncedX()) ? 1 : 0;
        return Refuses(ctx, self, action, x, nothingElse: false);
    }

    /// <summary>Whether casting <paramref name="card"/> now finishes an opponent through their library.</summary>
    public static bool CastFinishes(GameContext ctx, Player self, ICard card)
    {
        var definition = ctx.SpellDefinitions?.Invoke(card, self);
        if (OfCard(self, card, definition) is not { } action) return false;
        // Nobody could be decked by it, however much it draws.
        if (!ctx.AllPlayers.Any(p => !ReferenceEquals(p, self) && !p.HasLost
                && action.Takes(ctx, p, ctx.AllPlayers, AnyX) > Library(p))) return false;
        var x = definition is { HasVariableX: true } ? XCastRule.ChooseX(ctx, self, card) : 0;
        return Choices(ctx, self, action).Any(t => Finishes(ctx, self, action, t, x));
    }

    private static bool CanTake(GameContext ctx, Action action, bool drawsOnly = false) =>
        ctx.AllPlayers.Any(p => action.Takes(ctx, p, ctx.AllPlayers, AnyX, drawsOnly) > 0);

    private static bool Refuses(GameContext ctx, Player self, Action action, int x, bool nothingElse,
        IReadOnlyList<UpkeepDraw>? added = null, bool hasJoinedBenefit = false)
    {
        var spare = Spare(ctx, self, action.Source);
        var gains = false;
        var allowed = false;
        var costsCards = !hasJoinedBenefit && CostsCards(action.Effects);
        foreach (var targeted in Choices(ctx, self, action))
        {
            var mine = action.Takes(ctx, self, targeted, x);
            var finishes = Finishes(ctx, self, action, targeted, x);
            gains |= finishes || (costsCards ? WorthNaming(ctx, self, action, targeted, x, mine) : mine > 0);
            allowed |= finishes || (added is null ? mine == 0 || mine <= spare
                : mine == 0 && added.Count == 0
                    || !CostsTheNextDraw(ctx, self, action.Source, added, spare + NextDrawStep, mine));
        }
        return !allowed || ((nothingElse || costsCards) && !gains);
    }

    // Every opponent still in the game loses to it: they draw more than they hold, or it takes their last life, while the
    // bot draws no more than it holds (CR 704.5a-b, 104.3).
    private static bool Finishes(GameContext ctx, Player self, Action action, IReadOnlyList<Player> targeted, int x)
    {
        if (action.Takes(ctx, self, targeted, x) > Library(self) && !Saved(self)) return false;
        var opponents = ctx.AllPlayers.Where(p => !ReferenceEquals(p, self) && !p.HasLost).ToList();
        return opponents.Count > 0 && opponents.All(o => Decks(ctx, o, action, targeted, x) || Kills(o, action, targeted));
    }

    // Milling the last card loses nobody the game (CR 701.17b, 704.5b).
    private static bool Decks(GameContext ctx, Player player, Action action, IReadOnlyList<Player> targeted, int x) =>
        action.Takes(ctx, player, targeted, x, drawsOnly: true) > Library(player) && LosesToAnEmptyLibrary(player);

    // A player who can't make the draw past their last card doesn't try to (CR 121.2b, 614.17, 704.5b).
    private static bool LosesToAnEmptyLibrary(Player player) =>
        !Saved(player) && player.Replacements?.Prohibits(new DrawCardIntent(player) { Ahead = Library(player) }) != true;

    private static bool Kills(Player opponent, Action action, IReadOnlyList<Player> targeted) =>
        targeted.Contains(opponent) && action.Effects.SelectMany(Steps).Any(step =>
            step.DescribeRecipientChange() is { Who: Affected.Target, Damage: > 0 and var damage } && opponent.LifeTotal <= damage);

    private static IEnumerable<EffectDef> Steps(EffectDef effect) =>
        effect is EffectDef.Sequence sequence ? sequence.Steps.SelectMany(Steps) : [effect];

    private static IEnumerable<IReadOnlyList<Player>> Choices(GameContext ctx, Player self, Action action) =>
        LifeLossRule.PlayerChoices(ctx, self, action.Source, action.Requests);

    private static bool PureDraw(EffectDef? effect) =>
        effect is EffectDef.Sequence sequence
            ? sequence.Steps.All(s => s is EffectDef.Discard || PureDraw(s))
            : effect is EffectDef.Draw or EffectDef.PlayersDraw;

    private static Action? OfCard(Player self, ICard card, SpellDefinition? definition)
    {
        if (card.HasType(CardType.Instant) || card.HasType(CardType.Sorcery))
        {
            if (definition?.Effect is { } effect)
                return new Action(self, card, [effect], definition.TargetRequests);
            var printed = PrintedDraws(SharedCardData.Repo.GetByName(card.Name)?.OracleText);
            return printed > 0 ? new Action(self, card, [], [], printed) : null;
        }
        List<EffectDef> effects = [];
        List<TargetRequest> requests = [];
        foreach (var trigger in card.Abilities.OfType<TriggeredAbility>())
        {
            if (trigger.MandatoryEntryEffect is not { } entry) continue;
            effects.Add(entry);
            requests.AddRange(trigger.TargetRequests);
        }
        return effects.Count == 0 ? null : new Action(self, card, effects, requests, Entering: true);
    }

    private static Action? OfAbility(Player self, IAbility ability) => ability switch
    {
        ActivatedAbility { Source: ICard source, Definition: ActivatedAbilityDef def } activated =>
            new Action(self, source, [def.Effect], activated.TargetRequests),
        ActivatedAbility { Source: ICard source, Definition: CyclingDef { Quality.Count: 0 } } =>
            new Action(self, source, [], [], Printed: 1),
        LoyaltyAbility { DefinedEffect: { } effect } loyalty =>
            new Action(self, loyalty.Source, [effect], loyalty.TargetRequests),
        _ => null,
    };

    // ---- What is already waiting ----------------------------------------

    private static int Pending(GameContext? ctx, Player self, ICard? asking)
    {
        if (ctx is null) return 0;
        var taken = 0;
        foreach (var waiting in ctx.Stack.GetAll())
        {
            if (asking is not null && waiting is Majik.Core.Spells.Spell cast && ReferenceEquals(cast.Card, asking)) continue;
            if (waiting is TriggeredAbility { DefinedEffect: EffectDef.Mill mill, Source: ICard millSource } milling)
            {
                if (milling.OptionalPrompt is null)
                {
                    var probe = new LibraryTakeProbe(milling.Controller, millSource, 0, ctx,
                        [.. milling.ChosenTargets.SelectMany(slot => slot).OfType<Player>()])
                    {
                        TriggeringAmount = milling.TriggeringAmount, TriggeringPlayer = milling.TriggeringPlayer,
                        TriggeringCastManaSpent = milling.TriggeringCastManaSpent,
                    };
                    taken += mill.CardsTakenFromLibrary(probe, self, milling.DefendingPlayer);
                }
                continue;
            }
            var (action, targets, x) = waiting switch
            {
                Majik.Core.Spells.Spell spell => (
                    OfWaitingSpell(ctx, spell),
                    spell.ChosenTargets.OfType<Player>(), spell.ChosenX ?? 0),
                TriggeredAbility { DefinedEffect: { } effect, Source: ICard source } trigger => (
                    new Action(trigger.Controller, source, [effect], [],
                        TriggeringAmount: trigger.OptionalPrompt is null ? trigger.TriggeringAmount : null,
                        TriggeringPlayer: trigger.OptionalPrompt is null ? trigger.TriggeringPlayer : null,
                        TriggeringCastManaSpent: trigger.OptionalPrompt is null ? trigger.TriggeringCastManaSpent : null),
                    trigger.ChosenTargets.SelectMany(s => s).OfType<Player>(), 0),
                ActivatedAbility activated => (
                    OfAbility(activated.Controller, activated.AsPrinted()),
                    activated.ChosenTargets.SelectMany(s => s).OfType<Player>(), activated.AnnouncedX ?? 0),
                _ => (null, [], 0),
            };
            if (action is not null) taken += action.Takes(ctx, self, [.. targets], x);
        }
        return taken;
    }

    private static Action? OfWaitingSpell(GameContext ctx, Majik.Core.Spells.Spell spell)
    {
        var definition = ctx.SpellDefinitions?.Invoke(spell.Card, spell.Controller);
        return OfCard(spell.Controller, spell.Card, CastManaDrawForecast.OnStack(definition, spell));
    }

    // ---- X, targets and offers ------------------------------------------

    /// <summary>The X of a spell that draws the X announced: the least that finishes an opponent, else
    /// <paramref name="largest"/> bounded by what the bot may draw.</summary>
    public static int ChooseDrawnX(GameContext ctx, Player self, ICard card, SpellDefinition definition, int largest,
        Func<int, bool> allowed)
    {
        var action = OfCard(self, card, definition)!;
        var choices = Choices(ctx, self, action).ToList();
        var opponents = ctx.AllPlayers.Where(p => !ReferenceEquals(p, self) && !p.HasLost).ToList();
        foreach (var x in opponents.Select(p => Library(p) + 1).Distinct().Order())
            if (x <= largest && allowed(x) && choices.Any(t => Finishes(ctx, self, action, t, x))) return x;
        // At a table, one opponent finished is worth it while the bot keeps its own library.
        var spare = Spare(ctx, self, card);
        foreach (var x in opponents.Select(p => Library(p) + 1).Distinct().Order())
            if (x <= largest && allowed(x) && choices.Any(t =>
                    action.Takes(ctx, self, t, x) <= spare && opponents.Any(o => Decks(ctx, o, action, t, x))))
                return x;
        // Sized for the bot itself where it can be the one drawing: the X prompt comes before the target.
        var own = choices.Where(t => action.Takes(ctx, self, t, 1) > 0).ToList();
        var safe = largest;
        while (safe > 0 && (!allowed(safe) || (own.Count > 0 && !own.Any(t => action.Takes(ctx, self, t, safe) <= spare))))
            safe--;
        return safe;
    }

    /// <summary>The players for a target of an instruction that draws; null when this rule has no say.</summary>
    public static IReadOnlyList<object>? PickPlayers(GameContext ctx, Player self, TargetRequest request)
    {
        if (PairedDrawPolicy.Pick(ctx, request) is { } paired) return paired;
        var casting = ctx.Stack.BeingCast.LastOrDefault(c => ReferenceEquals(c.Caster, self));
        var (effect, slot) = TargetEffect.InstructionOf(
            request.Effect ?? (casting is null ? null : ctx.SpellDefinitions?.Invoke(casting.Card, self)?.Effect),
            request, request.RequirementIndex);
        var source = casting?.Card ?? self.Zones.Battlefield.GetCards().FirstOrDefault();
        if (effect is null || source is null) return null;
        var action = new Action(self, source, [effect], []);
        // Most targets are not of a draw: no pool or X is read for them.
        if (!CanTake(ctx, action, drawsOnly: true)) return null;
        var players = (request.LegalCandidates.Count > 0 && !request.CandidatesSynthesized
                ? request.LegalCandidates
                : TargetEvaluator.Pool(request.Spec, ctx, new TargetChooser(self, source, SourceIsSpell: casting is not null)))
            .OfType<Player>().Where(p => !p.HasLost).ToList();
        if (players.Count == 0) return null;

        var x = effect.DrawsAnnouncedX() && casting is not null ? XCastRule.ChooseX(ctx, self, casting.Card) : 0;
        var drawn = players.ToDictionary(p => p, p => action.Takes(ctx, p, [p], x, drawsOnly: true));
        // Only a slot whose players draw by being named.
        if (drawn.Values.All(n => n == 0)) return null;

        // The opponents it could name, the biggest threat first.
        List<object> ranked =
            [.. OpponentThreat.Rank(ctx, self).Select(r => r.Opponent).Where(players.Contains).Cast<object>()];
        List<object> finished = [.. ranked.Where(o => o is Player p && drawn[p] > Library(p) && LosesToAnEmptyLibrary(p))];
        if (finished.Count > 0 && request.MaxTargets > 0) return [finished[0]];
        // What else it does to the player named decides otherwise (a card and the life it costs).
        if (TargetEffect.OfSlot(effect, slot) is not null) return null;

        if (CostsCards(action.Effects) && MostCostly(self, action, ranked) is { } loser) return [loser];
        if (players.Contains(self) && drawn[self] <= Spare(ctx, self, casting?.Card)) return [self];
        if (request.MinTargets == 0) return [];
        // The card is a gift: the opponent who can use it least.
        return ranked.Count > 0 ? [ranked[^1]] : null;
    }

    /// <summary>Whether the bot says no to an offer to draw or mill ("draw two cards?", "mill three cards").</summary>
    public static bool DeclinesOffer(GameContext? ctx, Player self, string question)
    {
        var taken = Read(Offered(), question);
        return taken > 0 && taken > Spare(ctx, self);
    }

    // A spell no definition reads (a hand-written one): the cards its own text may have its caster draw.
    private static int PrintedDraws(string? oracle) =>
        oracle is null ? 0 : Read(Draws(), Reminder().Replace(oracle, ""));

    // Everything the text could take is added up, conditions and modes included; only what it says of an opponent is not.
    // A number it does not print ("that many", "for each") counts as more than a hand: held only from a short library.
    private static int Read(Regex takes, string text)
    {
        var taken = 0;
        foreach (Match match in takes.Matches(text))
            if (!match.Groups["other"].Success)
                taken += match.Groups["count"] is { Success: true, Value: var word } ? Number(word) : UnreadNumber;
        return taken;
    }

    private const int UnreadNumber = 10;

    private static int Number(string word) => word.ToLowerInvariant() switch
    {
        "a" or "an" or "one" => 1,
        "two" => 2,
        "three" => 3,
        "four" => 4,
        "five" => 5,
        "six" => 6,
        "seven" => 7,
        _ => int.TryParse(word, out var n) ? n : UnreadNumber,
    };

    private const string Other = @"(?<other>\b(?:opponents?(?: may)?|would|can't) )?";

    private const string Count = @"\b(?! step)(?: (?<count>an?(?! number)|one|two|three|four|five|six|seven|\d+)\b(?! cards? (?:for each|equal)))?";

    [GeneratedRegex(Other + @"\b(?:draws?|mills?)" + Count, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Offered();

    [GeneratedRegex(Other + @"\bdraws?" + Count, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Draws();

    [GeneratedRegex(@"\s*\([^)]*\)", RegexOptions.CultureInvariant)]
    private static partial Regex Reminder();
}
