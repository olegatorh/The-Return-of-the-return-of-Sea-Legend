using System;

namespace SeaDogs;

/// <summary>
/// The goods carousel of the cargo exchange between two ships (INI/INTERFACES/transfer_goods.ini, script transfer_goods.c): FillScroll puts the goods that at least one
/// of the two ships carries first and the rest after them with spec2 = true (the original draws those dimmed, still selectable). The owner wants the goods nobody carries
/// not shown at all. The script's indexing (pic order -> Goods[] via goodsNum) is untouched: the hidden entries only sit behind the visible ones, so the strip simply ends earlier.
/// The ship hold screen (INTERFACE/shiphold.c, ChangeScroll) fills its list the same way (goods in the hold first, the rest with spec2 = true) and gets the same filter;
/// there an empty hold shows an empty strip.
/// </summary>
public static class GoodsFilter
{
    /// <summary>The goods list of the exchange screen and of the ship hold screen: the node GOODSLIST of transfer_goods.ini / shiphold.ini only (the shop screens keep their dimmed entries).</summary>
    public static bool HidesEmpty(string iniFile, string node)
        => node.Equals("GOODSLIST", StringComparison.OrdinalIgnoreCase)
           && (iniFile.EndsWith("transfer_goods.ini", StringComparison.OrdinalIgnoreCase) || MayBeEmpty(iniFile));

    /// <summary>The hold screen may show an empty strip (nothing in the hold); the exchange screen always keeps at least one picture.</summary>
    public static bool MayBeEmpty(string iniFile)
        => iniFile.EndsWith("shiphold.ini", StringComparison.OrdinalIgnoreCase);

    /// <summary>How many leading pictures are shown: those before the first dimmed one (spec2 = true), at most <paramref name="listSize"/>; never fewer than one unless <paramref name="mayBeEmpty"/>.</summary>
    public static int VisibleCount(int listSize, Func<int, bool> isDimmed, bool mayBeEmpty = false)
    {
        int n = 0;
        while (n < listSize && !isDimmed(n)) n++;
        return Math.Max(mayBeEmpty ? 0 : 1, Math.Min(n, listSize));
    }
}
