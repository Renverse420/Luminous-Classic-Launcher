using System.ComponentModel;
using Avalonia.Media.Imaging;
using WheelWizard.Mods.GameBanana;

namespace WheelWizard.Mods.Views;

/// <summary>A mod on GameBanana. Its picture comes later than the rest.</summary>
public sealed class OnlineModCard(OnlineMod mod) : INotifyPropertyChanged
{
    private Bitmap? _picture;
    private bool _isAdded;

    public event PropertyChangedEventHandler? PropertyChanged;

    public OnlineMod Mod => mod;
    public string Name => mod.Name;
    public string Author => mod.Author;
    public int Likes => mod.Likes;

    /// <summary>It is on the player's list already.</summary>
    public bool IsAdded
    {
        get => _isAdded;
        set
        {
            if (_isAdded == value)
                return;
            _isAdded = value;
            PropertyChanged?.Invoke(this, new(nameof(IsAdded)));
        }
    }

    public Bitmap? Picture
    {
        get => _picture;
        set
        {
            _picture = value;
            PropertyChanged?.Invoke(this, new(nameof(Picture)));
        }
    }
}
