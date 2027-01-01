using Majik.Core.Abilities;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// CR 609.7a - "a source of your choice": one object, not its card. The card is a new object once it has changed
/// zones (CR 400.7), with one exception: a chosen permanent spell is still the chosen source as the permanent it
/// becomes.
/// </summary>
/// <param name="Card">The chosen object's card.</param>
/// <param name="Object">Which object of that card was chosen.</param>
/// <param name="AsSpell">The object was a spell when it was chosen.</param>
internal sealed record DamageSourceChoice(Card Card, ObjectRef Object, bool AsSpell)
{
    /// <summary>CR 609.7a. A source need not be able to deal damage and the choice does not target it.</summary>
    internal static async Task<DamageSourceChoice?> ChooseAsync(
        ResolutionContext resolution, Player you, ReplacementBus bus, ObjectFilter? quality,
        DamageMatch? allDamage = null, IReadOnlyDictionary<ObjectRef, int>? worth = null)
    {
        if (resolution.Game is not { } game) return null;
        var stack = ResolvingGame.Stack(resolution, null)?.TargetableOnStack() ?? [];
        var resolving = DamageSourceScope.Current is Spells.Spell { Card: Card card } spell
            ? (ObjectRef?)SpellObject(card, spell) : null;
        var services = ResolvingGame.Services(resolution);
        var referred = stack.Cast<object>().Concat(services?.Triggers.WaitingOrDelayed ?? [])
            .Select(entry => (Card: DamageSourceScope.SourceOf(Stack.StackEntry.Unwrap(entry)) as Card, Entry: entry))
            .Where(pair => pair.Card is not null)
            .Select(pair => Of(pair.Card!, pair.Entry));
        var coming = allDamage is null ? ChosenSourceShieldWorth.Coming(game, you) : [];
        var scores = worth ?? (allDamage is null ? null : TurnDamageWorth.ScoreChoices(game.AsSeenBy(you), allDamage));
        var current = EveryBattlefield.Permanents(you, chosen: null)
            .Concat(game.AllPlayers.Where(player => !player.HasLost)
                .SelectMany(player => player.Zones.Command.CardsView)
                .Where(card => card is not Card { HasFaceDownState: true }))
            .OfType<Card>().Select(card => Of(card, null));
        var damageEffects = bus.Registered<DamageIntent>();
        var candidates = referred.Concat(current)
            // What a resolution registered (CR 611.2). A card's own replacement, such as how it enters, is registered
            // wherever the card is, and would name a card in a hand or library (CR 400.2).
            .Concat(bus.All.Where(effect => effect is not PreventNextDamageFromChosenSourceShield
                    && bus.MadeFor(effect) is null && !bus.IsOfTheGame(effect))
                .OfType<IReplacementSource>().Select(effect => effect.Source).OfType<Card>()
                .Where(card => card.Zone is not (ZoneType.Hand or ZoneType.Library))
                .Select(card => Of(card, null)))
            .Concat(damageEffects.OfType<PreventNextDamageFromChosenSourceShield>().SelectMany(NamedBy))
            .Concat(damageEffects.Select(static effect => effect switch
            {
                TurnDamageShield shield => shield.ChosenSource,
                DamageRedirection redirect => redirect.ChosenSource,
                _ => null,
            }).OfType<DamageSourceChoice>())
            .Where(candidate => !candidate.Card.HasLeftTheGame && !candidate.Card.IsExiledFaceDown
                && candidate.Matches(quality))
            .OrderByDescending(candidate => scores?.GetValueOrDefault(candidate.Object)
                ?? coming.FirstOrDefault(hit => hit.Source.Object == candidate.Object).Amount)
            .ThenBy(candidate => candidate.Object == resolving ? 3
                : ReferenceEquals(candidate.Card.Controller, you) ? 2 : candidate.Card.IsPresentOnBattlefield ? 1 : 0)
            .ThenBy(candidate => candidate.AsSpell ? 0 : CurrentCharacteristics.IsCreature(candidate.Card) ? 1 : 2)
            .DistinctBy(candidate => candidate.Object)
            .ToList();
        if (candidates.Count == 0) return null;
        if (!resolution.Decisions.IsSeated(you)) return candidates[0];

        var cards = candidates.Select(candidate => (ICard)candidate.Card).Distinct().ToArray();
        var picked = await resolution.Decisions.FromPileAsync(you, cards, "source of your choice",
            BotIntent.Protection, resolution.Ct).ConfigureAwait(false);
        var matches = candidates.Where(candidate => ReferenceEquals(candidate.Card, picked)).ToArray();
        if (matches.Length < 2) return matches.FirstOrDefault();

        // A spell copy and the original can share a card representation. Let the player name either object.
        var options = matches.Select((candidate, index) => candidate.Label(stack, index + 1)).ToArray();
        var choice = new ChooseOption(you,
            new DecisionContext(DecisionReason.Modes, "Choose the source object.") { View = game }, options);
        var answer = await resolution.Decisions.Ask(choice, resolution.Ct).ConfigureAwait(false);
        return matches[answer.Count == 0 ? 0 : answer[0]];
    }

    private static IEnumerable<DamageSourceChoice> NamedBy(PreventNextDamageFromChosenSourceShield shield)
    {
        if (shield.Chosen is { } chosen) yield return chosen;
        if (shield.Aftermath is PreventionAftermath.ReturnDamage { Source: Card source } rider)
            yield return new(source, rider.RememberedSource?.Object ?? source.Ref, rider.FromSpell);
    }

    private string Label(IReadOnlyList<Stack.IStackObject> stack, int number)
    {
        var spell = stack.OfType<Spells.Spell>()
            .FirstOrDefault(entry => ReferenceEquals(entry.Card, Card) && SpellObject(Card, entry) == Object);
        if (spell is not null)
            return $"{number}. {Card.Name} ({(spell.IsCopy ? "spell copy" : "spell")}, controlled by {spell.Controller.Name})";
        return $"{number}. {Card.Name} ({(Card.Ref == Object ? "current object" : "earlier object")})";
    }

    internal bool Matches(ObjectFilter? quality)
    {
        var reference = Object.IsSpellCopy ? Card.Ref : Object;
        return Matches(quality, reference);
    }

    private bool Matches(ObjectFilter? quality, ObjectRef reference) => quality switch
    {
        null => true,
        // No snapshot is kept of a spell that has left the stack: its card still says what it was (CR 608.2h).
        ObjectFilter.HasColor color => (LastSeen(reference)?.Colors ?? CurrentCharacteristics.Colors(Card)).Contains(color.Color),
        ObjectFilter.HasCardType type => LastSeen(reference)?.Types.Contains(type.Type)
            ?? CurrentCharacteristics.HasType(Card, type.Type),
        ObjectFilter.Or either => Matches(either.A, reference) || Matches(either.B, reference),
        _ => false,
    };

    private DamageSourceCharacteristics? LastSeen(ObjectRef reference) =>
        TrackedObject.StillNames(Card, reference) && Card is not Permanent { IsPhasedOut: true } ? null
            : ObjectViews.LastSeen(Card, reference)?.DamageCharacteristics;

    /// <summary>The object the source of <paramref name="entry"/> was, else the card as it is now.</summary>
    internal static DamageSourceChoice Of(Card card, object? entry)
    {
        if (entry is Spells.Spell spell)
            return new(card, SpellObject(card, spell), true);
        var named = entry is null ? null : Stack.StackEntry.SourceObjectOf(entry);
        return new(card, named is { } source && source.CardId == card.Ref.CardId ? source : card.Ref, false);
    }

    internal static ObjectRef SpellObject(Card card, Spells.Spell spell) =>
        spell.IsCopy ? ObjectRef.ForSpellCopy(spell.Id) : spell.SourceObject ?? card.Ref;

    internal bool IsSourceOf(DamageIntent intent, ObjectFilter? quality)
    {
        if (!ReferenceEquals(intent.Source, Card)) return false;
        var dealing = intent.SourceInfo?.Object
            ?? (DamageSourceScope.Current is Spells.Spell spell && ReferenceEquals(spell.Card, Card)
                ? SpellObject(Card, spell) : Card.Ref);
        // From the stack straight to the battlefield: the spell resolved and became this permanent.
        if (dealing != Object && !(AsSpell && dealing.CardId == Object.CardId && dealing.Incarnation == Object.Incarnation + 1
            && (intent.SourceInfo?.LastKnown?.Zone ?? Card.Zone) == ZoneType.Battlefield)) return false;

        // CR 609.7b, 615.9: the same object must still have the required quality at the damage event.
        var reference = intent.SourceInfo?.LastKnown?.Ref ?? (dealing.IsSpellCopy ? Card.Ref : dealing);
        return Matches(quality, reference);
    }
}
