using System.Collections.ObjectModel;

namespace Roma.App.Days;

internal static class Rows
{
    /// <summary>
    /// Makes <paramref name="shown"/> match <paramref name="wanted"/> by adding, moving and removing rows.
    /// Rows that stay are kept, not remade, so the screen keeps their focus and typed text.
    /// </summary>
    public static void Reconcile<TRow, TItem>(
        ObservableCollection<TRow> shown,
        IReadOnlyList<TItem> wanted,
        Func<TRow, TItem, bool> isFor,
        Func<TItem, TRow> make,
        Action<TRow, TItem> update)
    {
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = i;
            while (at < shown.Count && !isFor(shown[at], wanted[i]))
            {
                at++;
            }

            if (at == shown.Count)
            {
                shown.Insert(i, make(wanted[i]));
            }
            else if (at != i)
            {
                shown.Move(at, i);
            }

            update(shown[i], wanted[i]);
        }

        while (shown.Count > wanted.Count)
        {
            shown.RemoveAt(shown.Count - 1);
        }
    }
}
