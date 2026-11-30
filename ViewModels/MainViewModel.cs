using CommunityToolkit.Mvvm.ComponentModel;

namespace ArhcVision.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial string Greeting { get; set; } = "Welcome to Avalonia!";
}
