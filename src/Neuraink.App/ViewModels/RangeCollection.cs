using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Neuraink.App.ViewModels;

/// <summary>A list shown in the window that is filled again in one go: one notice for the whole list, not one per row (fast with many rows).</summary>
public sealed class RangeCollection<T> : ObservableCollection<T>
{
    public void ResetTo(IEnumerable<T> items)
    {
        Items.Clear();
        foreach (var i in items) Items.Add(i);
        OnPropertyChanged(new PropertyChangedEventArgs("Count"));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
