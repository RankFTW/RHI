using RenoDXCommander.Services;
using RenoDXCommander.ViewModels;
using Xunit;

namespace RenoDXCommander.Tests;

public class RhiPicturesTests
{
    [Fact]
    public void BuildScreenshotPath_UsesPicturesFolderAndPerGameSubfolder()
    {
        var ts = new DateTime(2026, 12, 31, 0, 35, 42);
        var root = Path.Combine(Path.GetTempPath(), "rhi_pics_root");

        var full = CaptureProtocol.BuildScreenshotPath(root, "Atomic Heart", perGame: true, isSnip: false, timestamp: ts);
        Assert.Equal(Path.Combine(root, "Atomic Heart", "Atomic Heart_2026-12-31_00-35-42.png"), full);

        var snip = CaptureProtocol.BuildScreenshotPath(root, "Atomic Heart", perGame: true, isSnip: true, timestamp: ts);
        Assert.Equal(Path.Combine(root, "Atomic Heart", "Atomic Heart_Snip_2026-12-31_00-35-42.png"), snip);

        var flat = CaptureProtocol.BuildScreenshotPath(root, "Atomic Heart", perGame: false, isSnip: false, timestamp: ts);
        Assert.Equal(Path.Combine(root, "Atomic Heart_2026-12-31_00-35-42.png"), flat);

        Assert.EndsWith("RHI Pictures", CaptureProtocol.DefaultPicturesFolder(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EffectiveReShadeScreenshotHotkey_UnbindsWhenRhiIsProvider()
    {
        var st = new SettingsViewModel { ScreenshotHotkey = "44,0,0,0", ScreenshotProvider = CaptureProtocol.ProviderReShade };
        Assert.Equal("44,0,0,0", st.EffectiveReShadeScreenshotHotkey);

        st.ScreenshotProvider = CaptureProtocol.ProviderRhi;
        Assert.Equal("0,0,0,0", st.EffectiveReShadeScreenshotHotkey);
    }

    [Fact]
    public void ScreenshotLibrary_MergesRhiPicturesAndReShadeNewestFirst()
    {
        var root = Path.Combine(Path.GetTempPath(), "rhi_shots_merge_" + Guid.NewGuid().ToString("N"));
        var gameDir = Path.Combine(root, "game");
        var rhiPicDir = Path.Combine(root, "RHI Pictures", "MyGame");
        Directory.CreateDirectory(gameDir);
        Directory.CreateDirectory(rhiPicDir);
        try
        {
            var oldShot = Path.Combine(gameDir, "game_old.png");
            var newShot = Path.Combine(rhiPicDir, "MyGame_2026-12-31_00-35-42.png");
            File.WriteAllText(oldShot, "a");
            File.SetLastWriteTimeUtc(oldShot, new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc));
            File.WriteAllText(newShot, "b");
            File.SetLastWriteTimeUtc(newShot, new DateTime(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc));

            var (folder, shots) = ScreenshotLibraryService.FindWithShots(
                installPath: gameDir,
                rhiFolder: null,
                perGame: false,
                exePath: null,
                customFolder: null,
                rhiPicturesFolder: rhiPicDir,
                rhiPicturesPerGame: true,
                gameName: "MyGame",
                preferRhiPictures: true);

            Assert.Equal(Path.GetFullPath(rhiPicDir), folder);
            Assert.Equal(2, shots.Count);
            Assert.Equal(Path.GetFullPath(newShot), shots[0].FullName);
            Assert.Equal(Path.GetFullPath(oldShot), shots[1].FullName);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void MigrateLegacyScreenshots_MovesIntoPerGameFoldersAndCleansEmptyDir()
    {
        var root = Path.Combine(Path.GetTempPath(), "rhi_migrate_shots_" + Guid.NewGuid().ToString("N"));
        var videos = Path.Combine(root, "Videos", "RHI");
        var legacyShots = Path.Combine(videos, "Screenshots");
        var pictures = Path.Combine(root, "Pictures", "RHI Pictures");
        Directory.CreateDirectory(legacyShots);
        try
        {
            File.WriteAllText(Path.Combine(legacyShots, "Atomic Heart_Snip_2026-12-30_14-24-37.png"), "p1");
            File.WriteAllText(Path.Combine(legacyShots, "Desktop_2026-12-30_15-00-00.png"), "p2");

            var (moved, skipped) = CaptureProtocol.MigrateLegacyScreenshots(videos, pictures, perGame: true);
            Assert.Equal(2, moved);
            Assert.Equal(0, skipped);
            Assert.False(Directory.Exists(legacyShots));
            Assert.True(File.Exists(Path.Combine(pictures, "Atomic Heart", "Atomic Heart_Snip_2026-12-30_14-24-37.png")));
            Assert.True(File.Exists(Path.Combine(pictures, "Desktop", "Desktop_2026-12-30_15-00-00.png")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void MergeLegacyUnderscoreFolder_MergesIntoCleanFolderAndRemovesEmptyLegacyDir()
    {
        var root = Path.Combine(Path.GetTempPath(), "rhi_merge_underscore_" + Guid.NewGuid().ToString("N"));
        const string game = "The Chronicles of Myrtana: Archolos";
        var legacyDir = Path.Combine(root, "The Chronicles of Myrtana_ Archolos");
        var cleanDir = Path.Combine(root, "The Chronicles of Myrtana Archolos");
        Directory.CreateDirectory(legacyDir);
        Directory.CreateDirectory(cleanDir);
        try
        {
            File.WriteAllText(Path.Combine(legacyDir, "rhi_shot.png"), "rhi");
            File.WriteAllText(Path.Combine(cleanDir, "reshade_shot.png"), "rs");

            var (folder, shots) = ScreenshotLibraryService.FindWithShots(
                installPath: null,
                rhiFolder: null,
                perGame: true,
                exePath: null,
                customFolder: null,
                rhiPicturesFolder: CaptureProtocol.ResolvePicturesFolder(root, game, perGame: true),
                rhiPicturesPerGame: true,
                gameName: game,
                preferRhiPictures: true);

            Assert.Equal(Path.GetFullPath(cleanDir), folder);
            Assert.Equal(2, shots.Count);
            Assert.False(Directory.Exists(legacyDir));
            Assert.True(File.Exists(Path.Combine(cleanDir, "rhi_shot.png")));
            Assert.True(File.Exists(Path.Combine(cleanDir, "reshade_shot.png")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
