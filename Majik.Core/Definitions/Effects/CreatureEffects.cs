using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Create [a number of] [power]/[toughness] [colour] [subtypes] creature tokens with
    /// [keywords]" (CR 111.2, 111.4, 701.7a), named for its subtypes (CR 111.4).</summary>
    public sealed record CreateCreatureTokens(
        QuantityDef Count, int Power, int Toughness, ManaColor Color, Seq<CardSubtype> Subtypes, Seq<string> Keywords) : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (!CreatureTokenEffectFamily.CanWrite(this) || Count.SourceIn(writer) is not { } count) return null;
            var keywords = Keywords.Count == 0 ? "default" : $"Seq.Of({DefinitionLiterals.Literal(Keywords[0])})";
            writer.Namespaces.UnionWith(["Majik.Core.Cards.Types", "Majik.Core.Layers", "Majik.Core.ValueObjects"]);
            return $"new EffectDef.CreateCreatureTokens({count}, {DefinitionLiterals.Number(Power)}, {DefinitionLiterals.Number(Toughness)}, "
                + $"ManaColor.{Color}, Seq.Of(CardSubtype.{Subtypes[0]}), {keywords})";
        }

        internal override async ValueTask Resolve(EffectContext context)
        {
            var count = Count.Evaluate(context);
            if (count <= 0) return;
            var spec = CreatureTokenSpec(Power, Toughness, Color, Subtypes, Keywords);
            await TokenFactory.CreateOnBattlefieldAsync(spec, context.Controller, count, context.Resolution)
                .ConfigureAwait(false);
        }
    }

    private static TokenFactory.TokenSpec CreatureTokenSpec(int power, int toughness, ManaColor color,
        Seq<CardSubtype> subtypes, Seq<string> keywords = default)
    {
        var name = string.Join(' ', subtypes.Select(type => type == CardSubtype.TimeLord ? "Time Lord" : type.ToString())
            .Append("Token"));
        return new TokenFactory.TokenSpec(name, power, toughness, [.. subtypes], [.. keywords], [color]);
    }

    /// <summary>"Return target creature card ... from your graveyard to the battlefield" (CR 400.7,
    /// 603.6a): the target is read again as it resolves (CR 608.2b), and enters on the awaited move.</summary>
    public sealed record ReturnToBattlefield(Affected Who) : EffectDef
    {
        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Cards.BotIntent Intent => Cards.BotIntent.Buff;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var zones = ResolvingGame.Zones(context.Resolution, null) ?? you.Game?.Services.Zones;
            foreach (var card in Who.Resolve(context).OfType<ICard>().Where(card => card.Zone == ZoneType.Graveyard).ToList())
                await Fx.ReturnFromGraveyardToBattlefieldAsync(card, you, context.Resolution, zones).ConfigureAwait(false);
        }
    }

    /// <summary>"It deals that much damage to each other opponent": the source deals the triggering amount
    /// to every opponent but "that player", all at one time (CR 120.1, 608.2h). The source may have left:
    /// it still deals the damage, as it last existed (CR 608.2h, 113.7a).</summary>
    public sealed record DealThatMuchToEachOtherOpponent : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.Resolution.TriggeringAmount is not { } amount
                || context.Resolution.TriggeringPlayer is not { } damaged
                || context.Source is not { } source || context.Controller.Game is not { } game)
                return ValueTask.CompletedTask;
            var you = context.Controller;
            using var change = Fx.ChangeTogether(you);
            foreach (var opponent in ApnapOrdering.PlayersThisTurn(game.Players))
                if (!ReferenceEquals(opponent, you) && !ReferenceEquals(opponent, damaged) && !opponent.HasLost)
                    Fx.DealDamageFrom(source, opponent, amount);
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>"If it's the first combat phase of your turn, there is an additional combat phase after
    /// this phase" (CR 500.8, 506.1).</summary>
    public sealed record AdditionalCombatIfFirst : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            var services = ResolvingGame.Services(context.Resolution) ?? context.Controller.Game?.Services;
            if (services is { TurnState.CombatPhasesThisTurn: 1 }
                && ReferenceEquals(services.Effects.ActivePlayer, context.Controller))
                AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            return ValueTask.CompletedTask;
        }
    }
}
