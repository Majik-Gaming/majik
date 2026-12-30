using Majik.Core.Abilities;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Cards;
using Majik.Core.Decisions;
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
        ResolutionContext resolution, Player you, ICard? effectSource, ReplacementBus bus, ObjectFilter? quality)
    {
        if (resolution.Game is not { } game) return null;
        var stack = ResolvingGame.Stack(resolution, null)?.TargetableEntries() ?? [];
        var services = ResolvingGame.Services(resolution);
        var referred = stack.Cast<object>().Concat(services?.Triggers.WaitingOrDelayed ?? [])
            .Select(entry => (Card: DamageSourceScope.SourceOf(Stack.StackEntry.Unwrap(entry)) as Card, Entry: entry))
            .Where(pair => pair.Card is not null)
            .Select(pair => Of(pair.Card!, pair.Entry));
        var current = EveryBattlefield.Permanents(you, chosen: null)
            .Concat(game.AllPlayers.Where(player => !player.HasLost)
                .SelectMany(player => player.Zones.Command.CardsView)
                .Where(card => card is not Card { HasFaceDownState: true }))
            .OfType<Card>().Select(card => Of(card, null));
        var candidates = referred.Concat(current)
            .Concat(bus.All.OfType<IReplacementSource>().Select(effect => effect.Source).OfType<Card>()
                .Select(card => Of(card, null)))
            .Concat(bus.Registered<DamageIntent>().OfType<PreventNextDamageFromChosenSourceShield>()
                .Select(shield => shield.Chosen).OfType<DamageSourceChoice>())
            .Where(candidate => !candidate.Card.HasLeftTheGame && !candidate.Card.IsExiledFaceDown
                && (candidate.Card.IsPresentOnBattlefield || !ReferenceEquals(candidate.Card, effectSource))
                && candidate.Matches(quality))
            .OrderBy(candidate => ReferenceEquals(candidate.Card.Controller, you) ? 2 : candidate.Card.IsPresentOnBattlefield ? 1 : 0)
            .ThenBy(candidate => candidate.AsSpell ? 0 : CurrentCharacteristics.IsCreature(candidate.Card) ? 1 : 2)
            .DistinctBy(candidate => candidate.Card)
            .ToList();
        if (candidates.Count == 0) return null;

        var picked = resolution.Decisions.IsSeated(you)
            ? await resolution.Decisions.FromPileAsync(you, candidates.Select(candidate => (ICard)candidate.Card).ToArray(),
                "source of your choice", BotIntent.Protection, resolution.Ct).ConfigureAwait(false)
            : candidates[0].Card;
        return candidates.Find(candidate => ReferenceEquals(candidate.Card, picked));
    }

    private bool Matches(ObjectFilter? quality)
    {
        var reference = AsSpell && Object.CardId != Card.Ref.CardId ? Card.Ref : Object;
        return Matches(quality, reference);
    }

    private bool Matches(ObjectFilter? quality, ObjectRef reference) => quality switch
    {
        null => true,
        ObjectFilter.HasColor color => CurrentCharacteristics.Colors(Card, reference).Contains(color.Color),
        ObjectFilter.HasCardType type => Card.Ref == reference ? CurrentCharacteristics.HasType(Card, type.Type)
            : ObjectViews.LastSeen(Card, reference)?.DamageCharacteristics?.Types.Contains(type.Type) == true,
        ObjectFilter.Or either => Matches(either.A, reference) || Matches(either.B, reference),
        _ => false,
    };

    /// <summary>The object the source of <paramref name="entry"/> was, else the card as it is now.</summary>
    internal static DamageSourceChoice Of(Card card, object? entry)
    {
        if (entry is Spells.Spell spell)
            return new(card, spell.IsCopy ? ObjectRef.ForSpellCopy(spell.Id) : spell.SourceObject ?? card.Ref, true);
        var named = entry is null ? null : Stack.StackEntry.SourceObjectOf(entry);
        return new(card, named is { } source && source.CardId == card.Ref.CardId ? source : card.Ref, false);
    }

    internal bool IsSourceOf(DamageIntent intent)
    {
        if (!ReferenceEquals(intent.Source, Card)) return false;
        var dealing = intent.SourceInfo?.Object ?? Card.Ref;
        if (dealing == Object) return true;
        // From the stack straight to the battlefield: the spell resolved and became this permanent.
        return AsSpell && dealing.CardId == Object.CardId && dealing.Incarnation == Object.Incarnation + 1
            && (intent.SourceInfo?.LastKnown?.Zone ?? Card.Zone) == ZoneType.Battlefield;
    }
}
