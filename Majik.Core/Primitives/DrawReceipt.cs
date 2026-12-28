using Majik.Core.Players;

namespace Majik.Core.Primitives;

/// <summary>CR 121.2, 614.6, 614.11a. Actual draws by one seat from an instruction and its draw replacements.</summary>
internal sealed class DrawReceipt(Player player, DrawReceipt? parent)
{
    internal int Count { get; private set; }

    internal void Record(Player drawer)
    {
        if (ReferenceEquals(player, drawer)) Count++;
        parent?.Record(drawer);
    }
}
