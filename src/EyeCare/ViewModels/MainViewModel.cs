using System.Collections.ObjectModel;

namespace EyeCare.ViewModels;

public sealed class MainViewModel
{
    public ObservableCollection<ReminderCardViewModel> Cards { get; } = new();
    public ObservableCollection<CountdownCardViewModel> Countdowns { get; } = new();
}
