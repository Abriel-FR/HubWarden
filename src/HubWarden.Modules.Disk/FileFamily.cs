namespace HubWarden.Modules.Disk;

public enum FileFamily
{
    Other,
    Video,
    Image,
    Audio,
    Archive,
    Document,
    Program,
    DiskImage,
    System,
}

public static class FileFamilies
{
    private static readonly Dictionary<string, FileFamily> ByExtension = Build();

    /// <summary>Family of a file from its extension (folders and unknown types: Other).</summary>
    public static FileFamily Of(string fileName)
    {
        var ext = Path.GetExtension(fileName);
        return ext.Length > 1 && ByExtension.TryGetValue(ext, out var family) ? family : FileFamily.Other;
    }

    private static Dictionary<string, FileFamily> Build()
    {
        var map = new Dictionary<string, FileFamily>(StringComparer.OrdinalIgnoreCase);
        void Add(FileFamily family, string extensions)
        {
            foreach (var e in extensions.Split(' '))
            {
                map["." + e] = family;
            }
        }

        Add(FileFamily.Video, "mp4 mkv avi mov wmv webm m4v mpg mpeg ts flv");
        Add(FileFamily.Image, "jpg jpeg png gif bmp tif tiff webp heic heif raw cr2 nef arw dng psd svg ico");
        Add(FileFamily.Audio, "mp3 wav flac aac ogg m4a wma opus");
        Add(FileFamily.Archive, "zip 7z rar tar gz tgz bz2 xz zst cab");
        Add(FileFamily.Document, "pdf doc docx xls xlsx ppt pptx pps ppsx odt ods odp txt rtf csv md epub");
        Add(FileFamily.Program, "exe dll msi msix appx sys ocx");
        Add(FileFamily.DiskImage, "iso img vhd vhdx vmdk vdi wim esd");
        Add(FileFamily.System, "pak bin dat db sqlite log tmp etl cache");
        return map;
    }
}
