namespace Rewind.Mobile;

/// <summary>The few movements the app uses, in one place so they all feel alike.</summary>
public static class Anim
{
    /// <summary>Rises into place while fading in; a delay per item makes a list arrive as a wave.</summary>
    public static async void Enter(VisualElement view, int delay = 0)
    {
        view.Opacity = 0;
        view.TranslationY = 24;
        view.Scale = 0.96;
        await Task.Delay(delay);
        await Task.WhenAll(
            view.FadeToAsync(1, 260, Easing.CubicOut),
            view.TranslateToAsync(0, 0, 320, Easing.CubicOut),
            view.ScaleToAsync(1, 320, Easing.CubicOut));
    }

    /// <summary>Gives way under the finger and springs back.</summary>
    public static async Task Press(VisualElement view)
    {
        await view.ScaleToAsync(0.93, 70, Easing.CubicOut);
        await view.ScaleToAsync(1, 160, Easing.SpringOut);
    }

    /// <summary>A short touch in the hand, as the system's own buttons give; the phone's setting decides.</summary>
    public static void Tick()
    {
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); }
        catch (Exception e) when (e is FeatureNotSupportedException or PermissionException) { }
    }

    public static void OnTap(View view, Func<Task> action) => view.GestureRecognizers.Add(new TapGestureRecognizer
    {
        Command = new Command(async () => { Tick(); await Press(view); await action(); }),
    });
}
