using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Makes a printed condition true for a player by putting onto the battlefield what its filter asks for, built
/// from the filter's terms, so a game needs no card name for each condition. A term it does not know throws.</summary>
internal static class ConditionArrangement
{
    private sealed record Wanted(List<CardType> Types, List<CardSubtype> Subtypes, List<CardSupertype> Supertypes, List<string> Colors)
    {
        public bool OpposingController { get; set; }
        public ObjectFilter.WithCounters? Counters { get; set; }
    }

    /// <summary>The permanents that make the condition true for <paramref name="player"/> about <paramref name="bearer"/>,
    /// and how to take one away again so that it is false.</summary>
    public static Action Satisfy(TestGame game, Player player, Permanent bearer, ObjectFilter filter)
    {
        switch (filter)
        {
            case ObjectFilter.Or either:
                return Satisfy(game, player, bearer, either.A);
            case ObjectFilter.And both:
                var undoLeft = Satisfy(game, player, bearer, both.A);
                var undoRight = Satisfy(game, player, bearer, both.B);
                return () => { undoRight(); undoLeft(); };
            case ObjectFilter.GraveyardQuantity count:
                return GraveyardCountArrangement.Enable(game, player, count.Condition);
            case ObjectFilter.YouControlOne { Matching: ObjectFilter.And { A: ObjectFilter.IsCommander, B: ObjectFilter.OwnedByTheController } }:
                return Commander(game, player);
            case ObjectFilter.NonlandEntriesForYou entries:
                // CR 400.7: real entries. An entry cannot be taken back, so only the next turn makes it false again.
                for (var i = 0; i < entries.AtLeast; i++) game.Enter(player, Build(player, new([], [], [], []), token: false));
                return () =>
                {
                    using var scope = game.Game.EnterScope();
                    game.Services.TurnState.Reset();
                };
            case ObjectFilter.YouControlOne one:
                return Leaving(game, [Make(game, player, one.Matching)]);
            case ObjectFilter.YouControlSeveral several:
                // CR 109.5, 611.3a: a source of the required type counts toward its controller's
                // threshold. Put exactly enough beside it so that removing one turns the bonus off.
                var includesSource = several.Matching is ObjectFilter.HasCardType type
                    && bearer.Controller == player && bearer.HasType(type.Type);
                var needed = several.Count - (includesSource ? 1 : 0);
                return Leaving(game, [.. Enumerable.Range(0, needed).Select(_ => Make(game, player, several.Matching))]);
            case ObjectFilter.WithAttached worn:
                var attachment = Make(game, player, worn.Attachment);
                using (game.Game.EnterScope()) attachment.AttachTo(bearer);
                return Leaving(game, [attachment]);
            case ObjectFilter.WithCounters { Kind: { } kind } counters:
                var added = counters.AtLeast - bearer.Counters.Count(kind);
                using (game.Game.EnterScope()) bearer.Counters.Add(kind, added);
                return () =>
                {
                    using var scope = game.Game.EnterScope();
                    bearer.Counters.Remove(kind, added);
                };
            default:
                throw new NotSupportedException($"No arrangement for {filter}.");
        }
    }

    // CR 903.3: your commander, from the command zone or wherever an earlier undo left it. The game has to be a Commander one.
    private static Action Commander(TestGame game, Player player)
    {
        var commander = game.CommandersOf(player)[0];
        if (commander.Zone == ZoneType.Command) game.Place(player, commander);
        else
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(commander, commander.Zone, ZoneType.Battlefield, player);
        }

        return () =>
        {
            // CR 903.9a: it stays in exile.
            game.Script(player).QueueYesNo(false);
            game.Leave(commander, ZoneType.Exile);
        };
    }

    // Removing a battlefield enabler must not satisfy a second static condition in the graveyard (CR 611.3a).
    private static Action Leaving(TestGame game, Permanent[] made) => () => game.Leave(made[0], ZoneType.Exile);

    private static Permanent Make(TestGame game, Player player, ObjectFilter filter)
    {
        var wanted = new Wanted([], [], [], []);
        var token = Collect(filter, wanted);
        var controller = wanted.OpposingController
            ? game.Players.First(p => p.IsInGame && ContextOpponents.AreOpposed(player, p))
            : player;
        var enabler = game.Place(controller, Build(controller, wanted, token));
        if (wanted.Counters is { } counters)
            using (game.Game.EnterScope())
                enabler.Counters.Add(counters.Kind ?? CounterType.Charge, counters.AtLeast);
        return enabler;
    }

    private static Permanent Build(Player player, Wanted wanted, bool token)
    {
        var name = $"Fixture Enabler {Guid.NewGuid():N}";
        var cost = wanted.Colors.Count == 0 ? "{1}" : string.Concat(wanted.Colors.Select(c => "{" + c + "}"));
        var builder = wanted.Types.Contains(CardType.Land) || wanted.Subtypes.Any(LandSubtypes.All.Contains) ? CardDefinition.Land(name)
            : wanted.Types.Contains(CardType.Planeswalker) || wanted.Subtypes.Any(SubtypeClasses.Planeswalkers.Contains)
                ? CardDefinition.Planeswalker(name, cost, 3)
            : wanted.Types.Contains(CardType.Creature) ? CardDefinition.Creature(name, cost, 1, 1)
            : wanted.Subtypes.Any(ArtifactSubtypes.All.Contains) ? CardDefinition.Artifact(name, cost)
            : wanted.Subtypes.Any(SubtypeClasses.Enchantments.Contains) || wanted.Types.Contains(CardType.Enchantment)
                ? CardDefinition.Enchantment(name, cost)
            : wanted.Types.Contains(CardType.Artifact) ? CardDefinition.Artifact(name, cost)
            : CardDefinition.Creature(name, cost, 1, 1);
        if (wanted.Types.Contains(CardType.Creature) && wanted.Types.Contains(CardType.Artifact))
            builder.WithType(CardType.Artifact);
        foreach (var subtype in wanted.Subtypes) builder.WithSubtype(subtype);
        foreach (var supertype in wanted.Supertypes) builder.WithSupertype(supertype);
        // An Aura with no enchant ability may be attached to nothing (CR 704.5m).
        if (wanted.Subtypes.Contains(CardSubtype.Aura)) builder.WithAbility(new EnchantCreatureFamily.EnchantCreatureDef());
        var card = (Permanent)DefinitionBuild.Build(builder.Build(), player);
        if (token) card.IsToken = true;
        return card;
    }

    private static bool Collect(ObjectFilter filter, Wanted wanted)
    {
        switch (filter)
        {
            case ObjectFilter.And both:
                var first = Collect(both.A, wanted);
                return Collect(both.B, wanted) || first;
            case ObjectFilter.Or either:
                return Collect(either.A, wanted);
            case ObjectFilter.HasCardType type:
                wanted.Types.Add(type.Type);
                return false;
            case ObjectFilter.HasCardSubtype subtype:
                wanted.Subtypes.Add(subtype.Subtype);
                return false;
            case ObjectFilter.HasCardSupertype supertype:
                wanted.Supertypes.Add(supertype.Supertype);
                return false;
            case ObjectFilter.HasColor color:
                wanted.Colors.Add(color.Color switch
                {
                    Core.ValueObjects.ManaColor.White => "W",
                    Core.ValueObjects.ManaColor.Blue => "U",
                    Core.ValueObjects.ManaColor.Black => "B",
                    Core.ValueObjects.ManaColor.Red => "R",
                    _ => "G",
                });
                return false;
            case ObjectFilter.Not negated when negated == TargetPhraseFamily.Colorless:
            case ObjectFilter.NotTheSource or ObjectFilter.AnyObject:
                return false;
            case ObjectFilter.ControlledByAnOpponent:
                wanted.OpposingController = true;
                return false;
            case ObjectFilter.IsAToken:
                return true;
            case ObjectFilter.WithCounters counters:
                wanted.Counters = counters;
                return false;
            default:
                throw new NotSupportedException($"No arrangement for {filter}.");
        }
    }
}
