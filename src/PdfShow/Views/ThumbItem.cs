using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace PdfShow.Views;

public sealed class ThumbItem : INotifyPropertyChanged
{
    private ImageSource? _image;
    private bool _isCurrent, _hasNotes;

    public int Index { get; init; }
    public string Number => (Index + 1).ToString();
    public ImageSource? Image { get => _image; set { _image = value; On(); } }
    public bool IsCurrent { get => _isCurrent; set { if (_isCurrent != value) { _isCurrent = value; On(); } } }
    public bool HasNotes { get => _hasNotes; set { if (_hasNotes != value) { _hasNotes = value; On(); } } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void On([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}
