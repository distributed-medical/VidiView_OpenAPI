using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace VidiView.Api.Helpers;

/// <summary>
/// Compares hierarchy strings (e.g. "1/2/1", "1/11/0") segment by segment,
/// numerically, instead of a plain lexical string comparison.
/// </summary>
/// <remarks>Use to sort departments in desired order</remarks>
/// <example>var sortedDepartments = departments.OrderBy((d) => d.Hierarchy, HierarchyComparer.Instance).ToList();</example>
public sealed class HierarchyComparer : IComparer<string?>
{
    public static readonly HierarchyComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x == null) return -1;
        if (y == null) return 1;

        var xParts = x.Split('/');
        var yParts = y.Split('/');

        int length = Math.Min(xParts.Length, yParts.Length);
        for (int i = 0; i < length; i++)
        {
            int result = int.TryParse(xParts[i], out var xNum) && int.TryParse(yParts[i], out var yNum)
                ? xNum.CompareTo(yNum)
                : string.CompareOrdinal(xParts[i], yParts[i]);

            if (result != 0)
            {
                return result;
            }
        }

        // Shorter hierarchy (parent) sorts before its children
        return xParts.Length.CompareTo(yParts.Length);
    }
}