using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Rewind.Core.Input;

namespace Rewind.Desktop;

/// <summary>
/// The button pictures of the controller that is plugged in. They are named by where the button is on the pad
/// (south is the bottom one), so the same action always shows the right picture: Nintendo swaps A and B,
/// and "south" is B there.
/// </summary>
public sealed partial class PadStyle : ObservableObject
{
    public static PadStyle Current { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoPad))] private bool _hasPad;
    public bool NoPad => !HasPad;

    [ObservableProperty] private Bitmap? _south;
    [ObservableProperty] private Bitmap? _east;
    [ObservableProperty] private Bitmap? _west;
    [ObservableProperty] private Bitmap? _north;
    [ObservableProperty] private Bitmap? _lb;
    [ObservableProperty] private Bitmap? _rb;
    [ObservableProperty] private Bitmap? _start;
    [ObservableProperty] private Bitmap? _select;
    [ObservableProperty] private Bitmap? _dpad;

    public void Attach(IGamepads pads)
    {
        pads.Changed += () => Dispatcher.UIThread.Post(() => Load(pads.Style));
        Load(pads.Style);
    }

    private void Load(string style)
    {
        HasPad = style.Length > 0;
        if (!HasPad) return;
        Bitmap? Get(string role)
        {
            try { return new Bitmap(AssetLoader.Open(new Uri($"avares://Rewind.Desktop/Assets/Prompts/{style}/{role}.png"))); }
            catch (Exception e) when (e is IOException or FileNotFoundException) { return null; }
        }
        South = Get("south"); East = Get("east"); West = Get("west"); North = Get("north");
        Lb = Get("lb"); Rb = Get("rb"); Start = Get("start"); Select = Get("select"); Dpad = Get("dpad");
    }
}
