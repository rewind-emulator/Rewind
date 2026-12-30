using Microsoft.Maui.Controls.Shapes;
using Rewind.Core.Models;
using Rewind.Core.Services;

namespace Rewind.Mobile.Views;

/// <summary>The pieces the screens are made of.</summary>
internal static class Widgets
{
    /// <summary>Where the game was when it was last left, saved by itself.</summary>
    public static bool CanResume(GameItem game) => File.Exists(new SaveStore(game.Id).StatePath(SaveStore.AutoSlot));

    /// <summary>Whether the screen lies on its side, where height is what there is little of.</summary>
    public static bool Flat
    {
        get
        {
            var screen = DeviceDisplay.Current.MainDisplayInfo;
            return screen.Width > screen.Height;
        }
    }

    /// <summary>One height for every cover: a little taller than wide, like a game box; lower on a flat screen.</summary>
    public static double CoverHeight
    {
        get
        {
            var screen = DeviceDisplay.Current.MainDisplayInfo;
            return Flat ? 156 : Math.Round((screen.Width / screen.Density / 2 - 20) * 1.3);
        }
    }

    /// <summary>
    /// Lays a grid out for the way the screen is held, and again each time it is turned: two across upright,
    /// as many as fit when flat. <paramref name="template"/> is applied anew, so cards take their new size.
    /// </summary>
    public static void Adapt(Page page, CollectionView list, Func<object> template, double flatWidth = 138)
    {
        bool? flat = null;
        void Arrange()
        {
            if (page.Width <= 0 || flat == Flat) return;
            flat = Flat;
            list.ItemsLayout = new GridItemsLayout(Flat ? Math.Max(3, (int)(page.Width / flatWidth)) : 2, ItemsLayoutOrientation.Vertical);
            list.ItemTemplate = new DataTemplate(template);
        }
        page.SizeChanged += (_, _) => Arrange();
        Arrange();
    }

    /// <summary>The whole box art, or the console's picture on its colour.</summary>
    public static void Art(Grid art, GameItem game, double icon)
    {
        art.Children.Clear();
        if (game.CoverPath is { } cover)
        {
            art.BackgroundColor = Theme.Raised;
            // Box shapes differ by console. All of it shows; a faint copy fills what is left of the frame.
            art.Add(Backdrop(cover, 0.5));
            art.Add(new Image { Source = ImageSource.FromFile(cover), Aspect = Aspect.AspectFit });
        }
        else
        {
            art.BackgroundColor = Color.FromArgb(game.CoverColor);
            art.Add(new Image { Source = SystemImages.For(game.System), WidthRequest = icon, HeightRequest = icon, Opacity = 0.7 });
        }
    }

    /// <summary>
    /// A tiny copy of a picture: stretched, it is soft by itself. For lists, where a live blur behind every
    /// card costs a frame or more while scrolling.
    /// </summary>
    public static ImageSource? Soft(string picture)
    {
        try
        {
            var name = $"soft-{(uint)picture.GetHashCode(StringComparison.Ordinal):x}-{File.GetLastWriteTimeUtc(picture).Ticks:x}.png";
            var small = System.IO.Path.Combine(FileSystem.CacheDirectory, name);
            if (!File.Exists(small))
            {
                using var from = Android.Graphics.BitmapFactory.DecodeFile(picture, new Android.Graphics.BitmapFactory.Options { InSampleSize = 8 });
                if (from is null) return null;
                using var to = Android.Graphics.Bitmap.CreateScaledBitmap(from, 16, 22, true)!;
                using var file = File.Create(small);
                to.Compress(Android.Graphics.Bitmap.CompressFormat.Png!, 100, file);
            }
            return ImageSource.FromFile(small);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A picture out of focus, to lie behind something.</summary>
    public static Image Backdrop(string picture, double opacity)
    {
        var image = new Image { Source = ImageSource.FromFile(picture), Aspect = Aspect.AspectFill, Opacity = Blur.Supported ? opacity : opacity / 2 };
        image.HandlerChanged += (_, _) => Blur.Set(image.Handler?.PlatformView as Android.Views.View, 12);
        return image;
    }

    public static Border Rounded(View content, double radius = 14, Color? color = null) => new()
    {
        StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = radius }, Content = content,
        BackgroundColor = color ?? Colors.Transparent,
    };

    /// <summary>A row of choices of which one is marked.</summary>
    public static View Chips(IEnumerable<string> names, string chosen, Action<string> choose)
    {
        var row = new HorizontalStackLayout { Spacing = 8, Padding = new Thickness(2, 0) };
        foreach (var name in names)
        {
            var on = name == chosen;
            var chip = new Button
            {
                Text = name, FontSize = 12, CornerRadius = 16, HeightRequest = 32, MinimumHeightRequest = 32,
                Padding = new Thickness(12, 0), BorderWidth = 1,
                BackgroundColor = on ? Theme.Selected : Colors.Transparent, TextColor = on ? Theme.Accent : Theme.Muted,
                BorderColor = on ? Colors.Transparent : Theme.Button,
            };
            chip.Clicked += (_, _) => choose(name);
            row.Add(chip);
        }
        return new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = row };
    }

    /// <summary>A game in a list: small picture, name, a line under it.</summary>
    public static View GameRow(GameItem game, string detail, Func<GameItem, Task> open)
    {
        var art = new Grid { WidthRequest = 48, HeightRequest = 60 };
        Art(art, game, 28);
        var text = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center, Spacing = 2,
            Children =
            {
                new Label { Text = game.Title, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation },
                new Label { Text = detail, FontSize = 12, TextColor = Theme.Muted },
            },
        };
        var row = new Grid { ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }, ColumnSpacing = 14, Padding = new Thickness(0, 7) };
        row.Add(Rounded(art, 8), 0, 0);
        row.Add(text, 1, 0);
        row.Add(new Label { Text = "▶", TextColor = Theme.Muted, VerticalOptions = LayoutOptions.Center }, 2, 0);
        Anim.OnTap(row, () => open(game));
        return row;
    }
}
