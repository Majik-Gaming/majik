using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>CR 121.2b, 614.17 — cap actual draws this turn for each affected player.</summary>
internal sealed class DrawLimitReplacement(Permanent source, int maximum, bool opponentsOnly)
    : IReplacementEffect<DrawCardIntent>
{
    public bool IsProhibition => true;
    public bool OneShot => false;
    public object? Tag => null;

    public bool Applies(DrawCardIntent intent, IReadOnlyList<object> history) =>
        intent.Player.CardsDrawnThisTurn >= maximum && !intent.Player.HasLost &&
        source.Zone == ZoneType.Battlefield && !source.IsFaceDown && !source.HasLostItsOwnAbilities &&
        (!opponentsOnly || (source.Controller is { } controller && controller != intent.Player));

    public DrawCardIntent? Replace(DrawCardIntent intent, IReadOnlyList<object> history) => null;

    internal static void Attach(Permanent source, Func<IReadOnlyList<Player>> players, IEventBus? events,
        int maximum, bool opponentsOnly)
    {
        var limit = new DrawLimitReplacement(source, maximum, opponentsOnly);
        var registered = new HashSet<ReplacementBus>();
        events?.Subscribe<CardMovedEvent>(moved =>
        {
            if (ReferenceEquals(moved.Card, source)) Sync();
        });
        Sync();

        void Sync()
        {
            if (source.Zone == ZoneType.Battlefield)
            {
                // A live game shares one bus. The resolver supplies any separate buses on the legacy path.
                foreach (var player in source.Controller?.Game?.Players ?? players())
                    Register(player);
                // The legacy opponent resolver can omit the owner, who may become an opponent.
                Register(source.Owner);
                return;
            }

            foreach (var bus in registered) bus.Unregister(limit);
            registered.Clear();
        }

        void Register(Player? player)
        {
            if (player?.Replacements is { } bus && registered.Add(bus)) bus.Register(limit);
        }
    }
}
