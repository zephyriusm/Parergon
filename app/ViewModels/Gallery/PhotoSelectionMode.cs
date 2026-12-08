namespace Parergon.App.ViewModels.Gallery;

/// <summary>How a thumbnail click changes the Gallery photo selection.</summary>
public enum PhotoSelectionMode
{
    /// <summary>Select only the clicked photo and preview it.</summary>
    Single,

    /// <summary>Add or remove the clicked photo, keeping the previewed photo.</summary>
    Toggle,

    /// <summary>Select the range from the previewed photo to the clicked photo.</summary>
    Range,
}
