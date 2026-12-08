using Xunit;
using Yacr.Core;

namespace Yacr.Tests;

public class AppPathsTests
{
    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "yacr_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Find_walks_up_to_the_folder_containing_voices()
    {
        var root = NewTempDir();
        Directory.CreateDirectory(Path.Combine(root, "voices"));
        var deep = Path.Combine(root, "src", "App", "bin", "Debug");
        Directory.CreateDirectory(deep);

        var paths = AppPaths.Find(deep);

        Assert.Equal(Path.GetFullPath(root), paths.Root);
        Assert.Equal(Path.Combine(paths.Root, "voices"), paths.VoicesDir);
        Assert.Equal(Path.Combine(paths.Root, "settings.json"), paths.SettingsFile);
    }

    [Fact]
    public void Find_falls_back_to_start_dir_when_no_voices_folder_exists()
    {
        var start = Path.Combine(NewTempDir(), "a", "b");
        Directory.CreateDirectory(start);

        var paths = AppPaths.Find(start, maxLevels: 1);

        Assert.Equal(Path.GetFullPath(start), paths.Root);
    }

    [Fact]
    public void EnsureFolders_creates_the_asset_folders()
    {
        var paths = new AppPaths(NewTempDir());

        paths.EnsureFolders();

        Assert.True(Directory.Exists(paths.VoicesDir));
        Assert.True(Directory.Exists(paths.SoundbitesDir));
        Assert.True(Directory.Exists(paths.MusicDir));
    }
}
