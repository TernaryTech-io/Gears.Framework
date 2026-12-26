using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Gears.Data;

public static class IEnumerableExtentions
{
    public static void ForEach<T>(this IEnumerable<T> _this, Action<T> action)
    {
        foreach(T item in _this)
        {
            action(item);
        }
    }
    public static void ForEach<K,V>(this Dictionary<K,V> _this, Action<K,V> action)
        where K : notnull
    {
        foreach(var kvp in _this)
        {
            action(kvp.Key, kvp.Value);
        }
    }
}
