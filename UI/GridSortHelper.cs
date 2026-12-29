using System.ComponentModel;
using System.Windows.Controls;
using Win11Cleaner.Core;

namespace Win11Cleaner.UI;

/// <summary>
/// Shared sorting helper for every DataGrid/ICollectionView across WinMax.
/// </summary>
public static class GridSortHelper
{
    public static void ApplySort(
        ICollectionView? view,
        string? propertyName,
        bool descending,
        string? secondaryProperty = null,
        bool secondaryDescending = false)
    {
        if (view == null || string.IsNullOrWhiteSpace(propertyName)) return;

        using (view.DeferRefresh())
        {
            view.SortDescriptions.Clear();
            view.SortDescriptions.Add(new SortDescription(
                propertyName,
                descending ? ListSortDirection.Descending : ListSortDirection.Ascending));

            if (!string.IsNullOrWhiteSpace(secondaryProperty) &&
                !secondaryProperty.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                view.SortDescriptions.Add(new SortDescription(
                    secondaryProperty,
                    secondaryDescending ? ListSortDirection.Descending : ListSortDirection.Ascending));
            }
        }
    }

    public static void UpdateDirectionButton(Button? btn, bool descending)
    {
        if (btn == null) return;
        btn.Content = descending ? "↓" : "↑";
        btn.ToolTip = descending
            ? L.T("الترتيب: تنازلي (الأحدث / الأكبر أولاً) — اضغط للعكس", "Sort: Descending (Newest / Largest first) — click to flip")
            : L.T("الترتيب: تصاعدي (الأقدم / الأصغر / أ-ي) — اضغط للعكس", "Sort: Ascending (Oldest / Smallest / A-Z) — click to flip");
    }

    public static string SelectedTag(ComboBox? cmb, string fallback)
    {
        if (cmb?.SelectedItem is ComboBoxItem cbi && cbi.Tag is string tag && !string.IsNullOrWhiteSpace(tag))
            return tag;
        return fallback;
    }
}
