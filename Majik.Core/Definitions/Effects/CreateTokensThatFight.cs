using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Primitives;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Create one creature token for each member of a group, then pair the entrants
    /// with different members of that original group (CR 111.1, 400.7, 608.2c, 701.14).</summary>
    public sealed record CreateTokensThatFight(Affected.Each OpposingCreatures, int Power, int Toughness,
        ManaColor Color, Seq<CardSubtype> Subtypes) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Token | BotIntent.Removal;
        internal override IEnumerable<LinkDef> Links => OpposingCreatures.Links;
        internal override string? SelfWords => OpposingCreatures.SelfWords;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (!CreateTokensThatFightFamily.Supports(this) || OpposingCreatures.SourceIn(writer) is not { } group)
                return null;
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.ValueObjects"]);
            var subtypes = string.Join(", ", Subtypes.Select(subtype => $"CardSubtype.{subtype}"));
            return $"new EffectDef.CreateTokensThatFight({group}, {DefinitionLiterals.Number(Power)}, "
                + $"{DefinitionLiterals.Number(Toughness)}, ManaColor.{Color}, Seq.Of({subtypes}))";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var seats = context.Resolution.Game?.AllPlayers ?? you.Game?.Players ?? [];
            var opposingPlayers = ContextOpponents.Of(seats, you).ToHashSet();
            var opponents = OpposingCreatures.Resolve(context).OfType<Permanent>()
                .Where(card => card.Controller is { } controller && opposingPlayers.Contains(controller))
                .Select(card => new Fx.Fighter(card)).ToList();
            if (opponents.Count == 0) return;

            var spec = CreatureTokenSpec(Power, Toughness, Seq.Of(Color), Subtypes);
            var receipts = await TokenFactory.CreateEntrantsAsync(spec, you, opponents.Count, context.Resolution)
                .ConfigureAwait(false);
            var tokens = receipts.Select(receipt => new Fx.Fighter(receipt.Card, receipt.Object)).ToList();
            var fights = new List<Fx.FightPair>(Math.Min(opponents.Count, tokens.Count));
            var rc = context.Resolution;
            var decisions = rc.Decisions;
            while (NextPairing() is { } pairing)
            {
                if (seats.Count >= 2 && seats.Count(player => player.IsInGame) < 2) return;
                var selected = pairing.Options[0];
                if (pairing.Options.Count > 1)
                {
                    var chosen = await decisions.Ask(Question(pairing) with
                    {
                        RebuildAfterDeparture = _ =>
                        {
                            ReopenBrokenPairs();
                            if (NextPairing() is not { } refreshed || refreshed.Options.Count <= 1)
                                return null;
                            pairing = refreshed;
                            return Question(refreshed);
                        },
                    }, rc.Ct).ConfigureAwait(false);
                    if (chosen is null) continue; // The refreshed pairing can be forced, or the pools depleted.
                    var index = pairing.Options.FindIndex(fighter => ReferenceEquals(fighter.Current, chosen));
                    if (index < 0) continue;
                    selected = pairing.Options[index];
                }
                if (pairing.Fixed.Current is null || selected.Current is null) continue;

                var pair = pairing.PickToken ? new Fx.FightPair(selected, pairing.Fixed) : new Fx.FightPair(pairing.Fixed, selected);
                fights.Add(pair);
                tokens.Remove(pair.First);
                opponents.Remove(pair.Second);
            }

            await Fx.FightTogetherAsync(fights, rc).ConfigureAwait(false);

            (bool PickToken, Fx.Fighter Fixed, List<Fx.Fighter> Options)? NextPairing()
            {
                tokens.RemoveAll(static token => token.Current is null);
                opponents.RemoveAll(static opponent => opponent.Current is null);
                if (tokens.Count == 0 || opponents.Count == 0) return null;
                // Each member of the smaller group fights one from the larger group.
                return tokens.Count > opponents.Count ? (true, opponents[0], tokens) : (false, tokens[0], opponents);
            }

            ChooseOne<ICard> Question((bool PickToken, Fx.Fighter Fixed, List<Fx.Fighter> Options) next)
            {
                var name = CardNames.Current(next.Fixed.Current!).Display;
                var prompt = name.Length > 0 ? $"Choose a creature to fight {name}" : "Choose a creature to fight the face-down creature";
                // CR 608.2d, 608.2m, 800.4a,g. The spell continues during a departure. Its
                // existing resolution choice policy retires the offer and delegates when needed.
                return new(you, rc.ForObject(new DecisionContext(DecisionReason.FromPile, prompt)
                {
                    View = rc.Game?.AsSeenBy(you),
                    Chooser = you,
                    Intent = next.PickToken ? BotIntent.Buff : BotIntent.Removal,
                }), next.Options.Select(fighter => (ICard)fighter.Current!).ToArray());
            }

            void ReopenBrokenPairs()
            {
                for (var i = fights.Count - 1; i >= 0; i--)
                {
                    var pair = fights[i];
                    var token = pair.First.Current is not null;
                    var opponent = pair.Second.Current is not null;
                    if (token && opponent) continue;
                    if (token) tokens.Insert(0, pair.First);
                    if (opponent) opponents.Insert(0, pair.Second);
                    fights.RemoveAt(i);
                }
            }
        }
    }
}
