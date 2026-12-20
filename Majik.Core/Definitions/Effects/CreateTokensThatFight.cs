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

            var spec = CreatureTokenSpec(Power, Toughness, Color, Subtypes);
            var receipts = await TokenFactory.CreateEntrantsAsync(spec, you, opponents.Count, context.Resolution)
                .ConfigureAwait(false);
            var tokens = receipts.Select(receipt => new Fx.Fighter(receipt.Card, receipt.Object)).ToList();
            var fights = new List<Fx.FightPair>(Math.Min(opponents.Count, tokens.Count));
            while (tokens.Count > 0 && opponents.Count > 0)
            {
                // Entry and earlier answers may have ended some of the original objects.
                tokens.RemoveAll(static token => token.Current is null);
                opponents.RemoveAll(static opponent => opponent.Current is null);
                if (you.HasLost) return;
                if (tokens.Count == 0 || opponents.Count == 0) break;

                // Each member of the smaller group must fight. With extra tokens, choose which
                // token fights each opponent. With fewer, choose which opposing creatures fight.
                var pickToken = tokens.Count > opponents.Count;
                var fixedFighter = pickToken ? opponents[0] : tokens[0];
                var options = pickToken ? tokens : opponents;
                var selected = options[0];
                if (options.Count > 1)
                {
                    var name = CardNames.Current(fixedFighter.Current!).Display;
                    var candidates = options.Select(f => (ICard)f.Current!).ToArray();
                    var rc = context.Resolution;
                    var chosen = await rc.Decisions.FromPileAsync(you, candidates,
                        name.Length > 0 ? $"Choose a creature to fight {name}" : "Choose a creature to fight the face-down creature",
                        pickToken ? BotIntent.Buff : BotIntent.Removal, rc.Ct).ConfigureAwait(false);
                    if (you.HasLost) return;
                    selected = options[Array.IndexOf(candidates, chosen)];
                }
                if (fixedFighter.Current is null || selected.Current is null) continue;

                var pair = pickToken ? new Fx.FightPair(selected, fixedFighter) : new Fx.FightPair(fixedFighter, selected);
                fights.Add(pair);
                tokens.Remove(pair.First);
                opponents.Remove(pair.Second);
            }

            await Fx.FightTogetherAsync(fights, context.Resolution).ConfigureAwait(false);
        }
    }
}
