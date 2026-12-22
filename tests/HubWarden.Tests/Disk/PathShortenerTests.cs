using HubWarden.Presentation.Disk;

namespace HubWarden.Tests.Disk;

public sealed class PathShortenerTests
{
    private const string Long = @"J:\XboxGames\Warhammer\Content\bundle\153a87";

    [Theory]
    [InlineData(Long, 100, Long)]
    [InlineData(Long, 40, @"J:\...\Warhammer\Content\bundle\153a87")]
    [InlineData(Long, 25, @"J:\...\bundle\153a87")]
    [InlineData(Long, 3, @"J:\...\153a87")] // nothing fits: shortest form, trimmed by the view
    [InlineData(@"C:\file.bin", 3, @"C:\file.bin")]
    [InlineData(@"\\nas\photos\2025\a.jpg", 20, @"\\nas\...\2025\a.jpg")]
    [InlineData("Unreadable", 3, "Unreadable")]
    [InlineData(@"C:\", 1, @"C:\")]
    public void Keeps_the_drive_and_the_end_of_the_path(string path, int max, string expected) =>
        Assert.Equal(expected, PathShortener.Shorten(path, s => s.Length <= max));
}
