namespace KickStudio.App.Assets;

/// <summary>An editor for one asset file, shown in place of the code editor.</summary>
public interface IAssetEditor
{
    string FilePath { get; }

    bool IsDirty { get; }

    event Action? DirtyChanged;

    void Save();
}
