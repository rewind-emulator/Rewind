using Avalonia.Controls;
using Avalonia.Controls.Templates;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Rewind.Desktop;

/// <summary>Maps FooViewModel to Rewind.Desktop.Views.FooView, so view-models never reference views.</summary>
public sealed class ViewLocator : IDataTemplate
{
    public bool Match(object? data) => data is ObservableObject;

    public Control? Build(object? data)
    {
        if (data is null) return null;
        var name = data.GetType().Name.Replace("ViewModel", "View");
        var type = Type.GetType($"Rewind.Desktop.Views.{name}");
        return type is not null
            ? (Control)Activator.CreateInstance(type)!
            : new TextBlock { Text = $"No view for {name}" };
    }
}
