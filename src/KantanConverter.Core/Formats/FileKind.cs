namespace KantanConverter.Core.Formats;

/// <summary>Broad category of a file, decided from its leading bytes.</summary>
public enum FileKind
{
    Unknown,
    Image,
    Pdf,
    Video,
    Audio,
}
